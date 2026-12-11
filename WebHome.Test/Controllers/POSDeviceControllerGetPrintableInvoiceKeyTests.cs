using System.Security.Cryptography;
using System.Text;
using CommonLib.Core.DataWork;
using Microsoft.AspNetCore.Mvc;
using ModelCore.DataEntity;
using ModelCore.Helper;
using ModelCore.Locale;
using ModelCore.Models.ViewModel;
using WebHome.Controllers;
using WebHome.Test.Infrastructure;

namespace WebHome.Test.Controllers
{
    /// <summary>
    /// POSDeviceController.GetPrintableInvoiceKey 單元測試。
    ///
    /// 測試資料：
    ///   賣方 A (CompanyID=1) —— 呼叫端，持有 POS Token
    ///   開立人 B (CompanyID=2) —— A 為 B 的代理 (InvoiceIssuerAgent: Agent=A, Issuer=B)
    ///   無關營業人 C (CompanyID=3)
    ///
    ///   發票 101 (A, PDF待傳輸)        → 應回傳
    ///   發票 102 (B, PDF待傳輸)        → 應回傳（代理範圍）
    ///   發票 103 (C, PDF待傳輸)        → 不應回傳（越權）
    ///   發票 104 (A, 僅 Xml待傳輸)     → 不應回傳（非待列印）
    ///   發票 105 (A, 無待辦)           → 不應回傳
    ///   發票 110 (A, PDF待傳輸)        → 應回傳；刻意比 101 先寫入，用來驗證依 InvoiceID 排序
    /// </summary>
    public class POSDeviceControllerGetPrintableInvoiceKeyTests : IDisposable
    {
        private const int SellerAId = 1;
        private const int IssuerBId = 2;
        private const int OtherCId = 3;

        private const string SellerAReceiptNo = "12345678";
        private const string IssuerBReceiptNo = "23456789";
        private const string OtherCReceiptNo = "34567890";

        private static readonly Guid SellerAKey = Guid.Parse("11111111-2222-3333-4444-555555555555");
        private static readonly Guid OtherCKey = Guid.Parse("99999999-8888-7777-6666-555555555555");

        private const string Seed = "0123456789ABCDEF";

        private readonly string _databaseName = $"POSDevice_{Guid.NewGuid():N}";
        private readonly List<IDisposable> _disposables = new();

        public POSDeviceControllerGetPrintableInvoiceKeyTests()
        {
            SeedData();
        }

        public void Dispose()
        {
            foreach (var d in _disposables)
            {
                d.Dispose();
            }
        }

        #region 驗證成功

        [Fact]
        public void ValidAuth_ReturnsOwnAndAgentIssuerPendingPdfInvoices_OrderedByInvoiceId()
        {
            var controller = CreateController();
            var viewModel = new POSDeviceViewModel
            {
                company_id = SellerAReceiptNo,
                Seed = Seed,
                Authorization = ComputeAuthorization(SellerAReceiptNo, SellerAKey, Seed),
            };

            var result = Invoke(controller, viewModel);

            Assert.Null(result.Message);
            Assert.NotNull(result.KeyItems);
            Assert.Equal(new[] { 101, 102, 110 }, DecryptAll(result.KeyItems!));
            Assert.Equal(3, result.RecordCount);
        }

        [Fact]
        public void SeedAndAuthorizationFromHeaders_AreUsedWhenMissingInBody()
        {
            var controller = CreateController();
            controller.RequestHeaders["Seed"] = Seed;
            controller.RequestHeaders["Authorization"] = ComputeAuthorization(SellerAReceiptNo, SellerAKey, Seed);

            var result = Invoke(controller, new POSDeviceViewModel { company_id = SellerAReceiptNo });

            Assert.Null(result.Message);
            Assert.Equal(new[] { 101, 102, 110 }, DecryptAll(result.KeyItems!));
        }

        [Fact]
        public void BodyValues_TakePrecedenceOverHeaders()
        {
            var controller = CreateController();
            controller.RequestHeaders["Seed"] = "header-seed";
            controller.RequestHeaders["Authorization"] = "invalid-header-auth";

            var result = Invoke(controller, new POSDeviceViewModel
            {
                company_id = SellerAReceiptNo,
                Seed = Seed,
                Authorization = ComputeAuthorization(SellerAReceiptNo, SellerAKey, Seed),
            });

            Assert.Null(result.Message);
            Assert.Equal(3, result.RecordCount);
        }

        [Fact]
        public void CompanyIdWithSurroundingWhitespace_IsTrimmed()
        {
            var controller = CreateController();

            var result = Invoke(controller, new POSDeviceViewModel
            {
                company_id = $"  {SellerAReceiptNo}  ",
                Seed = Seed,
                Authorization = ComputeAuthorization(SellerAReceiptNo, SellerAKey, Seed),
            });

            Assert.Null(result.Message);
            Assert.Equal(3, result.RecordCount);
        }

        [Fact]
        public void IssuerAuthenticatedWithAgentToken_ReturnsOnlyIssuerScope()
        {
            // CheckAuthToken 允許以代理（A）的 Token 代表開立人（B）驗證；
            // 此時 seller = B，B 沒有再代理其他開立人，故只回傳 B 自己的發票。
            // 注意：伺服器以「金鑰持有者」的統編（token.Company.ReceiptNo = A）計算，
            // 而非請求的 company_id（B）。
            var controller = CreateController();

            var result = Invoke(controller, new POSDeviceViewModel
            {
                company_id = IssuerBReceiptNo,
                Seed = Seed,
                Authorization = ComputeAuthorization(SellerAReceiptNo, SellerAKey, Seed),
            });

            Assert.Null(result.Message);
            Assert.Equal(new[] { 102 }, DecryptAll(result.KeyItems!));
        }

        [Fact]
        public void AgentToken_SignedWithIssuerReceiptNo_ReturnsAuthFailure()
        {
            // 鎖定現行行為：以代理金鑰代表開立人時，若用開立人（B）統編計算 Authorization 會失敗。
            var controller = CreateController();

            var result = Invoke(controller, new POSDeviceViewModel
            {
                company_id = IssuerBReceiptNo,
                Seed = Seed,
                Authorization = ComputeAuthorization(IssuerBReceiptNo, SellerAKey, Seed),
            });

            AssertAuthFailure(result);
        }

        [Fact]
        public void NoPendingPdfInvoices_ReturnsEmptyArray()
        {
            using (var db = new TestApplicationDbContext(_databaseName))
            {
                db.Set<DataProcessQueue>().RemoveRange(db.Set<DataProcessQueue>());
                db.SaveChanges();
            }

            var controller = CreateController();
            var result = Invoke(controller, new POSDeviceViewModel
            {
                company_id = SellerAReceiptNo,
                Seed = Seed,
                Authorization = ComputeAuthorization(SellerAReceiptNo, SellerAKey, Seed),
            });

            Assert.Null(result.Message);
            Assert.NotNull(result.KeyItems);
            Assert.Empty(result.KeyItems!);
            Assert.Equal(0, result.RecordCount);
        }

        #endregion

        #region 確認（LastReceivedKey）

        private POSDeviceViewModel AuthorizedRequest(params string[]? lastReceivedKey) => new POSDeviceViewModel
        {
            company_id = SellerAReceiptNo,
            Seed = Seed,
            Authorization = ComputeAuthorization(SellerAReceiptNo, SellerAKey, Seed),
            LastReceivedKey = lastReceivedKey,
        };

        [Fact]
        public void LastReceivedKey_RemovesAcknowledgedQueue_AndReturnsRemaining()
        {
            var first = Invoke(CreateController(), AuthorizedRequest());
            var ack = first.KeyItems!.Where(k => k.DecryptKeyValue() != 110).ToArray();

            var second = Invoke(CreateController(), AuthorizedRequest(ack));

            Assert.Null(second.Message);
            Assert.Equal(new[] { 110 }, DecryptAll(second.KeyItems!));
            Assert.False(HasPdfQueue(101));
            Assert.False(HasPdfQueue(102));
        }

        [Fact]
        public void LastReceivedKey_WholeBatch_ReturnsEmpty()
        {
            var first = Invoke(CreateController(), AuthorizedRequest());

            var second = Invoke(CreateController(), AuthorizedRequest(first.KeyItems!));

            Assert.Empty(second.KeyItems!);
            Assert.Equal(0, second.RecordCount);
        }

        [Fact]
        public void LastReceivedKey_OnlyRemovesPdfStep()
        {
            using (var db = new TestApplicationDbContext(_databaseName))
            {
                db.Set<DataProcessQueue>().Add(new DataProcessQueue
                {
                    DocID = 101,
                    StepID = (int)Naming.InvoiceStepDefinition.Xml待傳輸,
                    ProcessType = 0,
                    DispatchDate = DateTime.Now,
                });
                db.SaveChanges();
            }

            Invoke(CreateController(), AuthorizedRequest(101.EncryptKey()));

            using var check = new TestApplicationDbContext(_databaseName);
            Assert.False(HasPdfQueue(101));
            Assert.True(check.Set<DataProcessQueue>().Any(q => q.DocID == 101 && q.StepID == (int)Naming.InvoiceStepDefinition.Xml待傳輸));
        }

        [Fact]
        public void LastReceivedKey_OutOfScopeInvoice_IsNotRemoved()
        {
            // C 的發票不在 A 的授權範圍，即使帶上其鍵值也不可移除
            Invoke(CreateController(), AuthorizedRequest(103.EncryptKey()));

            Assert.True(HasPdfQueue(103));
        }

        [Fact]
        public void LastReceivedKey_InvalidKeys_AreIgnored()
        {
            var result = Invoke(CreateController(), AuthorizedRequest("not-base64!!", "", Convert.ToBase64String(new byte[] { 1, 2, 3 })));

            Assert.Null(result.Message);
            Assert.Equal(new[] { 101, 102, 110 }, DecryptAll(result.KeyItems!));
        }

        [Fact]
        public void LastReceivedKey_WithAuthFailure_DoesNotRemoveQueue()
        {
            var request = AuthorizedRequest(101.EncryptKey());
            request.Authorization = ComputeAuthorization(SellerAReceiptNo, OtherCKey, Seed);

            AssertAuthFailure(Invoke(CreateController(), request));
            Assert.True(HasPdfQueue(101));
        }

        private bool HasPdfQueue(int docId)
        {
            using var db = new TestApplicationDbContext(_databaseName);
            return db.Set<DataProcessQueue>().Any(q => q.DocID == docId && q.StepID == (int)Naming.InvoiceStepDefinition.PDF待傳輸);
        }

        #endregion

        #region 驗證失敗

        [Fact]
        public void WrongAuthorization_ReturnsAuthFailure()
        {
            var controller = CreateController();

            var result = Invoke(controller, new POSDeviceViewModel
            {
                company_id = SellerAReceiptNo,
                Seed = Seed,
                Authorization = ComputeAuthorization(SellerAReceiptNo, SellerAKey, "another-seed"),
            });

            AssertAuthFailure(result);
        }

        [Fact]
        public void TokenOfUnrelatedCompany_ReturnsAuthFailure()
        {
            // C 的 Token 不可用來存取 A 的資料
            var controller = CreateController();

            var result = Invoke(controller, new POSDeviceViewModel
            {
                company_id = SellerAReceiptNo,
                Seed = Seed,
                Authorization = ComputeAuthorization(SellerAReceiptNo, OtherCKey, Seed),
            });

            AssertAuthFailure(result);
        }

        [Fact]
        public void UnknownCompanyId_ReturnsAuthFailure()
        {
            var controller = CreateController();

            var result = Invoke(controller, new POSDeviceViewModel
            {
                company_id = "00000000",
                Seed = Seed,
                Authorization = ComputeAuthorization("00000000", SellerAKey, Seed),
            });

            AssertAuthFailure(result);
        }

        [Fact]
        public void MissingSeedAndAuthorization_ReturnsAuthFailure()
        {
            var controller = CreateController();

            var result = Invoke(controller, new POSDeviceViewModel { company_id = SellerAReceiptNo });

            AssertAuthFailure(result);
        }

        [Fact]
        public void InvalidModelState_ReturnsModelErrorWithoutQuerying()
        {
            var controller = CreateController();
            controller.ModelState.AddModelError("company_id", "統編格式錯誤");

            var result = Invoke(controller, new POSDeviceViewModel
            {
                company_id = SellerAReceiptNo,
                Seed = Seed,
                Authorization = ComputeAuthorization(SellerAReceiptNo, SellerAKey, Seed),
            });

            Assert.Contains("統編格式錯誤", result.Message);
            Assert.Null(result.KeyItems);
        }

        #endregion

        #region helpers

        private TestablePOSDeviceController CreateController()
        {
            // 每個 controller 使用全新的 DbContext（與 seed 用的不同），
            // 確保導覽屬性是由 Lazy Loading 讀取，而非 seed 時的 change tracker 修補。
            var db = new TestApplicationDbContext(_databaseName);
            var models = new GenericDbContext<ApplicationDbContext>(db);
            var controller = new TestablePOSDeviceController(models);
            _disposables.Add(controller);
            _disposables.Add(db);
            return controller;
        }

        private static QueryViewModel Invoke(POSDeviceController controller, POSDeviceViewModel viewModel)
        {
            var actionResult = controller.GetPrintableInvoiceKey(viewModel);
            if (actionResult is ContentResult content)
            {
                Assert.Equal("application/json", content.ContentType);
                return Newtonsoft.Json.JsonConvert.DeserializeObject<QueryViewModel>(content.Content!)!;
            }
            var json = Assert.IsType<JsonResult>(actionResult);
            return Assert.IsType<QueryViewModel>(json.Value);
        }

        private static void AssertAuthFailure(QueryViewModel result)
        {
            Assert.Equal("驗證失敗!!", result.Message);
            Assert.Null(result.KeyItems);
        }

        private static int[] DecryptAll(string[] keyItems)
            => keyItems.Select(k => k.DecryptKeyValue()).ToArray();

        /// <summary>
        /// 依 docs/POS/pos-device-auth.md 獨立計算：
        /// Base64(ToHexString(SHA256([統編] + [KeyID] + [Seed])))
        /// </summary>
        private static string ComputeAuthorization(string receiptNo, Guid keyId, string seed)
        {
            var digest = SHA256.HashData(Encoding.UTF8.GetBytes($"{receiptNo}{keyId}{seed}"));
            var hex = Convert.ToHexString(digest).ToLowerInvariant();
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(hex));
        }

        private void SeedData()
        {
            using var db = new TestApplicationDbContext(_databaseName);

            db.Set<Organization>().AddRange(
                new Organization { CompanyID = SellerAId, ReceiptNo = SellerAReceiptNo, CompanyName = "賣方A" },
                new Organization { CompanyID = IssuerBId, ReceiptNo = IssuerBReceiptNo, CompanyName = "開立人B" },
                new Organization { CompanyID = OtherCId, ReceiptNo = OtherCReceiptNo, CompanyName = "無關C" });

            db.Set<OrganizationToken>().AddRange(
                new OrganizationToken { CompanyID = SellerAId, KeyID = SellerAKey, Thumbprint = "A", X509Certificate = "A" },
                new OrganizationToken { CompanyID = OtherCId, KeyID = OtherCKey, Thumbprint = "C", X509Certificate = "C" });

            db.Set<InvoiceIssuerAgent>().Add(new InvoiceIssuerAgent { AgentID = SellerAId, IssuerID = IssuerBId });

            // 110 先寫入，驗證結果依 InvoiceID 排序而非寫入順序
            AddInvoice(db, 110, SellerAId, Naming.InvoiceStepDefinition.PDF待傳輸);
            AddInvoice(db, 101, SellerAId, Naming.InvoiceStepDefinition.PDF待傳輸);
            AddInvoice(db, 102, IssuerBId, Naming.InvoiceStepDefinition.PDF待傳輸);
            AddInvoice(db, 103, OtherCId, Naming.InvoiceStepDefinition.PDF待傳輸);
            AddInvoice(db, 104, SellerAId, Naming.InvoiceStepDefinition.Xml待傳輸);
            AddInvoice(db, 105, SellerAId, null);

            db.SaveChanges();
        }

        private static void AddInvoice(ApplicationDbContext db, int invoiceId, int sellerId, Naming.InvoiceStepDefinition? step)
        {
            var doc = new CDS_Document
            {
                DocID = invoiceId,
                DocDate = DateTime.Now,
                DocType = (int)Naming.DocumentTypeDefinition.E_Invoice,
            };
            db.Set<CDS_Document>().Add(doc);

            db.Set<InvoiceItem>().Add(new InvoiceItem
            {
                InvoiceID = invoiceId,
                SellerID = sellerId,
                TrackCode = "AB",
                No = invoiceId.ToString("00000000"),
                InvoiceDate = DateTime.Now,
            });

            if (step.HasValue)
            {
                db.Set<DataProcessQueue>().Add(new DataProcessQueue
                {
                    DocID = invoiceId,
                    StepID = (int)step.Value,
                    ProcessType = 0,
                    DispatchDate = DateTime.Now,
                });
            }
        }

        #endregion
    }
}
