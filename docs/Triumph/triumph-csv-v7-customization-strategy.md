# Triumph CSV 介面規格 v7 客製化修改策略

- 依據：《Triumph_CSV系統介面規格書_v7》（發行日期 2026/12/16），與 v5（2026/11/24）比較
- 前提：v7 的異動只給 Triumph 一個客戶使用；其他使用者繼續用現有規格，行為不能改變
- 待確認問題清單（致 SYSTEX）：<https://claude.ai/artifact/PLGiD9Mq4yGv2HWRJFJuL4>

## 結論

v7 要做成一條**專屬通道**：新的進入點、解析器、驗證／儲存邏輯和附屬表都只給 Triumph 用。現有的 CSV 解析器和共用流程不改語意。

程式裡已有同類型的做法可以照抄：

- `Naming.InvoiceProcessType` 搭配 `ProcessorUnit/Execution/*ForCBE*`、`*ForVAC*` 這些專屬 Processor
- `InvoiceManagerForCBE` 這種客戶專屬的 Manager 子類別

## 背景：v7 對現有程式的影響

| 層 | 現有程式 | v7 需要的改變 |
|---|---|---|
| CSV 解析 | `ModelExtension/Helper/ERP*Parser.cs`（四支，CSV 轉 `InvoiceRoot` 等 XML） | 開立第 2、3 欄改成 SAP 單號和日期；各 CSV 新增 INDICATOR 和 Data_ID；折讓明細新增原 SAP 單號 |
| 伺服器端 | `UploadInvoiceAutoTrackNo` 和各驗證器 | 作廢、折讓的 SAP 單號要另外存，並做重複檢查；折讓要能用原 SAP 單號反查多張原發票；OT 不送財政部 |
| 回覆檔 | `AutomationItem*`（`ModelCore/Schema/TXN/Exchange.cs`） | 新增 SAP 四欄；回覆順序必須和請求檔一致；折讓對多張原發票時重複標籤 |

語意衝突：現有的 `CancelInvoice.CancelDataNumber` 和 `Allowance.DataNumber` 存的是「原發票的單據號碼」，用來反查原發票。v7 的 Data_ID 卻是「當次 SAP 單據號碼」。這兩個欄位不能直接拿來存 v7 的值。

## 1. 入口：用「通道」分流

- 在 `Naming.InvoiceProcessType` 新增 Triumph 專用的四個值：開立、作廢、折讓、作廢折讓 CSV。
- 每種各寫一支 Processor，例如 `TriumphInvoiceCsvProcessor`，比照 `InvoiceExcelRequestForCBEProcessor` 的寫法。
- 分流依據是「從哪個資料夾或 API 進來」，不在共用程式裡寫 `if (統編 == Triumph)`。
- Processor 開頭再驗一次：上傳的賣方必須是有開通這條通道的機構。可以用 `OrganizationStatus.InvoiceClientDefaultProcessType`，或新增一個旗標。

## 2. 解析器：另寫新類別，舊的不改

- 新增 `TriumphInvoiceCsvParser` 等四支，集中放在 `ModelExtension/Custom/Triumph/`。
- 欄位對應、`yyyyMMdd` 日期轉換、INDICATOR、Data_ID 都在新解析器處理。
  - 伺服器端的 `InvoiceRootFormatValidator` 只接受 `yyyy/MM/dd`，所以日期要先轉成這個格式。
- 現有四支 `ERP*Parser` 保持原樣。
- 現有程式的 bug 另開 commit 處理，不要混進這次客製：
  - `ERPAllowanceParser.ConvertToXml` 呼叫的是 `ERPInvoiceParser`。
  - `ERPAllowanceCancellationParser.ConvertToXml` 呼叫的是 `ERPInvoiceCancellationParser`。

## 3. 伺服器端：沿用核心，差異放在子類別

- 開立、作廢、折讓的配號、驗證、建檔都沿用現有的 `InvoiceManagerV3` 和驗證器。
- Triumph 不同的地方，放在子類別（例如 `TriumphInvoiceManager`）或 Processor 的前後處理：
  - **呼叫核心前**：
    - 檢查 SAP 單號是否重複。
    - 用原 SAP 單號反查原發票（D05）。
    - 把結果填進現有欄位，例如反查到的原發票號碼填進 `OriginalInvoiceNumber`，讓核心照原本的方式處理。
  - **呼叫核心後**：
    - 把 SAP 單號和 INDICATOR 寫進附屬表。
    - 組出 Triumph 格式的回覆檔。
- 共用的 `CancelDataNumber`、`Allowance.DataNumber` 維持現有語意；Triumph 的當次單號存到附屬表。

## 4. 資料庫：新增附屬表，不動核心表

建議新增 `TriumphSourceDocument`：

| 欄位 | 說明 |
|---|---|
| DocID | 對應 CDS_Document／發票或折讓 |
| DocType | 開立／作廢／折讓／作廢折讓 |
| SellerID | 賣方 |
| DataID | 當次 SAP 單號 |
| Indicator | CR／EC／SU／OT／NO |
| OriginalDataID | 原發票的 SAP 單號（折讓用） |
| ReceivedAt | 收件時間 |

- 唯一索引建在 `(SellerID, DocType, DataID)` 上。如果 SYSTEX 回覆 B2 說四種單據共用同一個號碼空間，就拿掉 DocType。
- 新增一張表不會鎖到既有的大表，也符合正式 DB 是 SQL Server 2019 Standard 版（沒有線上 DDL）的限制。

## 5. 回覆檔：另訂 Triumph 回覆類別

- 建議新增 `TriumphResponseItem` 系列類別，不直接在 `AutomationItem*` 上加欄位。原因是 v7 的回覆在三方面和現有結構不同：
  - 順序規則：必須和請求檔的 M 列順序一致。現有做法是先列失敗、再列成功。
  - SAP 四欄。
  - 折讓對應多張原發票時，`OriginalReference` 和 `OriginalInvoiceNumber` 要重複出現。
- 如果想沿用 `AutomationItem`，只能加「可為 null 的欄位」。XmlSerializer 遇到 null 不會輸出該欄位，所以其他客戶的回覆內容不會改變。順序規則還是要在 Triumph 的 Processor 裡另外處理。

## 6. 唯一需要修改共用程式的地方：OT 不送財政部

- 「開立但不送財政部」最後要在 Turnkey 派送流程排除，這段是所有客戶共用的。
- 建議在派送查詢裡加一個排除條件：附屬表 `Indicator = 'OT'` 的資料不派送。其他客戶在附屬表裡沒有資料，所以不受影響。
- 改完一定要跑派送流程的回歸測試。
- 要不要做、怎麼做，取決於 SYSTEX 對 C1 的回覆（OT 要不要配號、要不要申報）。

## 7. 防止影響其他客戶

- **回歸測試**：在 WebHome.Test 加上現有四支 `ERP*Parser` 和 `AutomationItem` 的輸出快照測試，用固定的輸入 CSV 比對產出的 XML。v7 開發期間這些測試必須一直通過。
- **開關**：Triumph 的 Processor 只有在機構旗標打開時才接受資料，上線和回退都只要改設定。
- **檔案位置**：客製程式集中放在 `Custom/Triumph/`。之後如果有第二個客戶也要 SAP 介接，再把共通部分抽出來，現在不要預先泛化。

## 動工順序

1. 補現有解析器和回覆的快照測試，作為「其他客戶不受影響」的基準。
2. 新增附屬表和 ProcessType。
3. 寫 Triumph 解析器。這部分不受 SYSTEX 回覆影響，可以先開工。
4. 等 SYSTEX 回覆 A 類（回覆檔）和 C 類（INDICATOR）題目後，再做 Manager 子類別、回覆檔和 OT 派送排除。

## 待 SYSTEX／加值中心確認後才能定案的項目

| 題號 | 內容 | 影響 |
|---|---|---|
| A1、A2 | `OriginalReference`／`SapBilling` 標籤名稱；日期格式 DD.MM.YYYY | 回覆類別 |
| A3～A5 | 作廢、折讓回覆的 ④ 日期語意 | 回覆類別 |
| B1 | 作廢 CSV 的 INDICATOR 放在第 10 還是第 13 欄 | 作廢解析器 |
| B2 | Data_ID 的唯一性範圍 | 附屬表唯一索引 |
| C1～C4 | OT／NO／未知值的處理方式 | 派送排除、錯誤處理 |
| D05 | 折讓用原 SAP 單號反查原發票 | 折讓前處理 |
| D11 | B2C 統編填十個零 | 現有驗證器已支援，影響小 |
