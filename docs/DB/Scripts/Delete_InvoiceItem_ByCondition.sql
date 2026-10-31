/* =====================================================================
   依條件刪除電子發票 (dbo.InvoiceItem) 及其所有關聯資料
   ---------------------------------------------------------------------
   依據：docs/DB/*.sql 之 Schema (EIVO03, 2026/10/4 匯出)

   刪除策略
   - InvoiceItem.InvoiceID 即 CDS_Document.DocID，且 FK_InvoiceItem_CDS_Document
     為 ON DELETE CASCADE。比照既有 dbo.DeleteInvoice，以「刪除 CDS_Document」
     為入口，讓 CASCADE 帶走 InvoiceItem 及大多數子表。
   - 下列 FK 為 NO ACTION（不會連動刪除，會擋住 DELETE），必須先手動清除：
       [InvoiceItem 層]  InvoiceMail, InvoicePrintQueue, InvoicePaperRequest,
                         DocumentPostLog, InvoiceAllowance(*)
       [CDS_Document 層] DerivedDocument(SourceID), DocumentProcessLog
                         (+DocumentReasonForRefusal), DocumentReturn,
                         center.DocumentFlowStep, SMSNotificationQueue,
                         SMSNotificationLog, proc.ProcessRequestDocument
       [CASCADE 鏈中]    ExceptionLog(CASCADE) ← proc.ProcessRequest.LogID
                         (NO ACTION) → 改為 SET NULL
       [折讓層]          InvoiceAllowanceItemExtension
   - (*) 發票若已開立折讓單 (InvoiceAllowance.InvoiceID)：
       @IncludeAllowance = 0 → 該發票跳過不刪，並列於預覽清單
       @IncludeAllowance = 1 → 連同折讓單 (其 CDS_Document) 一併刪除
   - DerivedDocument：以本發票為來源衍生的文件 (如作廢/註銷文件) 會遞迴一併刪除，
     與 dbo.DeleteInvoice 行為一致。

   使用方式
   1. 設定下方條件參數（條件之間為 AND，至少須指定一個）。
   2. 先以 @DryRun = 1 執行，檢視預覽結果（不會異動任何資料）。
   3. 確認無誤後改 @DryRun = 0 正式執行；大量資料依 @BatchSize 分批 Commit。
   ===================================================================== */
USE [EIVO03];
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;

/* ---------------------- 條件參數 ---------------------- */
DECLARE @TrackCode        nvarchar(8)  = NULL;          -- 字軌，例：N'AB'
DECLARE @NoStart          nvarchar(16) = NULL;          -- 起始號碼，例：N'12345678'
DECLARE @NoEnd            nvarchar(16) = NULL;          -- 結束號碼 (單張時與 @NoStart 相同；NULL = 同 @NoStart)
DECLARE @InvoiceDateFrom  date         = NULL;          -- 發票日期起 (含)，例：'2026-09-01'
DECLARE @InvoiceDateTo    date         = NULL;          -- 發票日期迄 (含)，例：'2026-10-31'
DECLARE @SellerID         int          = NULL;          -- (選用) 限定開立人 Organization.CompanyID，日期區間刪除時強烈建議指定

/* ---------------------- 執行選項 ---------------------- */
DECLARE @IncludeAllowance bit = 0;                      -- 1 = 連同折讓單一併刪除
DECLARE @DryRun           bit = 1;                      -- 1 = 僅預覽；0 = 正式刪除
DECLARE @BatchSize        int = 1000;                   -- 每批刪除的發票張數

/* ---------------------- 參數檢核 ---------------------- */
IF @NoEnd IS NULL SET @NoEnd = @NoStart;

IF @TrackCode IS NULL AND @NoStart IS NULL
   AND @InvoiceDateFrom IS NULL AND @InvoiceDateTo IS NULL
BEGIN
    RAISERROR(N'至少須指定一個條件 (字軌/號碼/發票日期)，避免誤刪全部發票。', 16, 1);
    RETURN;
END

IF @NoStart IS NOT NULL AND @TrackCode IS NULL
BEGIN
    RAISERROR(N'指定發票號碼時必須同時指定字軌 @TrackCode。', 16, 1);
    RETURN;
END

IF @InvoiceDateFrom IS NOT NULL AND @InvoiceDateTo IS NOT NULL AND @InvoiceDateFrom > @InvoiceDateTo
BEGIN
    RAISERROR(N'@InvoiceDateFrom 不可大於 @InvoiceDateTo。', 16, 1);
    RETURN;
END

DECLARE @DateToExcl datetime = CASE WHEN @InvoiceDateTo IS NULL THEN NULL
                                    ELSE DATEADD(DAY, 1, CAST(@InvoiceDateTo AS datetime)) END;

/* ---------------------- 暫存表 ---------------------- */
IF OBJECT_ID('tempdb..#Target') IS NOT NULL DROP TABLE #Target;
IF OBJECT_ID('tempdb..#Inv')    IS NOT NULL DROP TABLE #Inv;
IF OBJECT_ID('tempdb..#Doc')    IS NOT NULL DROP TABLE #Doc;

CREATE TABLE #Target (InvoiceID int NOT NULL PRIMARY KEY, HasAllowance bit NOT NULL);
CREATE TABLE #Inv    (InvoiceID int NOT NULL PRIMARY KEY);
CREATE TABLE #Doc    (DocID int NOT NULL PRIMARY KEY, Kind char(1) NOT NULL);  -- I=發票, A=折讓, D=衍生文件

/* 1. 篩選符合條件的發票 */
INSERT INTO #Target (InvoiceID, HasAllowance)
SELECT  i.InvoiceID,
        CASE WHEN EXISTS (SELECT 1 FROM dbo.InvoiceAllowance a WHERE a.InvoiceID = i.InvoiceID)
             THEN 1 ELSE 0 END
FROM    dbo.InvoiceItem i
WHERE   (@TrackCode       IS NULL OR i.TrackCode = @TrackCode)
  AND   (@NoStart         IS NULL OR i.No BETWEEN @NoStart AND @NoEnd)
  AND   (@InvoiceDateFrom IS NULL OR i.InvoiceDate >= @InvoiceDateFrom)
  AND   (@DateToExcl      IS NULL OR i.InvoiceDate <  @DateToExcl)
  AND   (@SellerID        IS NULL OR i.SellerID = @SellerID)
OPTION (RECOMPILE);

DECLARE @Total int, @Skipped int;
SELECT @Total   = COUNT(*),
       @Skipped = SUM(CASE WHEN HasAllowance = 1 AND @IncludeAllowance = 0 THEN 1 ELSE 0 END)
FROM   #Target;

PRINT N'符合條件發票數：' + CAST(@Total AS nvarchar(20));
PRINT N'因已開折讓而跳過：' + CAST(ISNULL(@Skipped, 0) AS nvarchar(20));

IF @IncludeAllowance = 0
    DELETE FROM #Target WHERE HasAllowance = 1;

/* =====================================================================
   2. 預覽模式
   ===================================================================== */
IF @DryRun = 1
BEGIN
    INSERT INTO #Inv (InvoiceID) SELECT InvoiceID FROM #Target;

    INSERT INTO #Doc (DocID, Kind) SELECT InvoiceID, 'I' FROM #Inv;
    IF @IncludeAllowance = 1
        INSERT INTO #Doc (DocID, Kind)
        SELECT a.AllowanceID, 'A' FROM dbo.InvoiceAllowance a JOIN #Inv v ON v.InvoiceID = a.InvoiceID
        WHERE NOT EXISTS (SELECT 1 FROM #Doc d WHERE d.DocID = a.AllowanceID);
    WHILE 1 = 1
    BEGIN
        INSERT INTO #Doc (DocID, Kind)
        SELECT DISTINCT dd.DocID, 'D' FROM dbo.DerivedDocument dd JOIN #Doc s ON s.DocID = dd.SourceID
        WHERE NOT EXISTS (SELECT 1 FROM #Doc d WHERE d.DocID = dd.DocID);
        IF @@ROWCOUNT = 0 BREAK;
    END

    /* 2-1 待刪發票清單 */
    SELECT  i.InvoiceID, i.TrackCode, i.No, i.InvoiceDate, i.SellerID, t.HasAllowance
    FROM    dbo.InvoiceItem i JOIN #Target t ON t.InvoiceID = i.InvoiceID
    ORDER BY i.InvoiceDate, i.TrackCode, i.No;

    /* 2-2 因已開折讓而跳過的發票 */
    IF @IncludeAllowance = 0 AND ISNULL(@Skipped, 0) > 0
        SELECT  N'跳過(已開折讓)' AS Note, i.InvoiceID, i.TrackCode, i.No, i.InvoiceDate, a.AllowanceID, a.AllowanceNumber
        FROM    dbo.InvoiceItem i
        JOIN    dbo.InvoiceAllowance a ON a.InvoiceID = i.InvoiceID
        WHERE   (@TrackCode       IS NULL OR i.TrackCode = @TrackCode)
          AND   (@NoStart         IS NULL OR i.No BETWEEN @NoStart AND @NoEnd)
          AND   (@InvoiceDateFrom IS NULL OR i.InvoiceDate >= @InvoiceDateFrom)
          AND   (@DateToExcl      IS NULL OR i.InvoiceDate <  @DateToExcl)
          AND   (@SellerID        IS NULL OR i.SellerID = @SellerID);

    /* 2-3 各關聯表受影響筆數 */
    SELECT T.TableName, T.Rows FROM (
              SELECT N'CDS_Document (發票)'         AS TableName, COUNT(*) AS Rows FROM #Doc WHERE Kind = 'I'
    UNION ALL SELECT N'CDS_Document (折讓)',          COUNT(*) FROM #Doc WHERE Kind = 'A'
    UNION ALL SELECT N'CDS_Document (衍生文件)',      COUNT(*) FROM #Doc WHERE Kind = 'D'
    UNION ALL SELECT N'InvoiceDetails',               COUNT(*) FROM dbo.InvoiceDetails        x JOIN #Inv v ON v.InvoiceID = x.InvoiceID
    UNION ALL SELECT N'InvoiceBuyer',                 COUNT(*) FROM dbo.InvoiceBuyer          x JOIN #Inv v ON v.InvoiceID = x.InvoiceID
    UNION ALL SELECT N'InvoiceSeller',                COUNT(*) FROM dbo.InvoiceSeller         x JOIN #Inv v ON v.InvoiceID = x.InvoiceID
    UNION ALL SELECT N'InvoiceAmountType',            COUNT(*) FROM dbo.InvoiceAmountType     x JOIN #Inv v ON v.InvoiceID = x.InvoiceID
    UNION ALL SELECT N'InvoiceCarrier',               COUNT(*) FROM dbo.InvoiceCarrier        x JOIN #Inv v ON v.InvoiceID = x.InvoiceID
    UNION ALL SELECT N'InvoiceDonation',              COUNT(*) FROM dbo.InvoiceDonation       x JOIN #Inv v ON v.InvoiceID = x.InvoiceID
    UNION ALL SELECT N'InvoiceCancellation',          COUNT(*) FROM dbo.InvoiceCancellation   x JOIN #Inv v ON v.InvoiceID = x.InvoiceID
    UNION ALL SELECT N'InvoiceWinningNumber',         COUNT(*) FROM dbo.InvoiceWinningNumber  x JOIN #Inv v ON v.InvoiceID = x.InvoiceID
    UNION ALL SELECT N'InvoiceMail (NO ACTION)',      COUNT(*) FROM dbo.InvoiceMail           x JOIN #Inv v ON v.InvoiceID = x.InvoiceID
    UNION ALL SELECT N'InvoicePrintQueue (NO ACTION)',COUNT(*) FROM dbo.InvoicePrintQueue     x JOIN #Inv v ON v.InvoiceID = x.InvoiceID
    UNION ALL SELECT N'InvoicePaperRequest (NO ACTION)',COUNT(*) FROM dbo.InvoicePaperRequest x JOIN #Inv v ON v.InvoiceID = x.InvoiceID
    UNION ALL SELECT N'DocumentPostLog (NO ACTION)',  COUNT(*) FROM dbo.DocumentPostLog       x JOIN #Inv v ON v.InvoiceID = x.InvoiceID
    UNION ALL SELECT N'DocumentProcessLog (NO ACTION)',COUNT(*) FROM dbo.DocumentProcessLog   x JOIN #Doc d ON d.DocID = x.DocID
    UNION ALL SELECT N'DocumentReturn (NO ACTION)',   COUNT(*) FROM dbo.DocumentReturn        x JOIN #Doc d ON d.DocID = x.DocID
    UNION ALL SELECT N'DocumentFlowStep (NO ACTION)', COUNT(*) FROM center.DocumentFlowStep   x JOIN #Doc d ON d.DocID = x.DocID
    UNION ALL SELECT N'SMSNotificationQueue (NO ACTION)',COUNT(*) FROM dbo.SMSNotificationQueue x JOIN #Doc d ON d.DocID = x.DocID
    UNION ALL SELECT N'SMSNotificationLog (NO ACTION)',COUNT(*) FROM dbo.SMSNotificationLog   x JOIN #Doc d ON d.DocID = x.DocID
    UNION ALL SELECT N'ProcessRequestDocument (NO ACTION)',COUNT(*) FROM proc.ProcessRequestDocument x JOIN #Doc d ON d.DocID = x.DocID
    UNION ALL SELECT N'ProcessRequest.LogID → NULL',  COUNT(*) FROM proc.ProcessRequest pr
                                                      JOIN dbo.ExceptionLog el ON el.LogID = pr.LogID
                                                      JOIN #Doc d ON d.DocID = el.DocID
    ) T;

    PRINT N'*** 預覽模式 (@DryRun = 1)，未異動任何資料 ***';
    RETURN;
END

/* =====================================================================
   3. 正式刪除 (分批，每批一個交易)
   ===================================================================== */
DECLARE @Batch int = 0, @Deleted int = 0, @Rows int;

WHILE EXISTS (SELECT 1 FROM #Target)
BEGIN
    SET @Batch += 1;
    TRUNCATE TABLE #Inv;
    TRUNCATE TABLE #Doc;

    INSERT INTO #Inv (InvoiceID)
    SELECT TOP (@BatchSize) InvoiceID FROM #Target ORDER BY InvoiceID;

    -- 發票本身
    INSERT INTO #Doc (DocID, Kind) SELECT InvoiceID, 'I' FROM #Inv;

    -- 折讓單 (僅 @IncludeAllowance = 1 時會有)
    INSERT INTO #Doc (DocID, Kind)
    SELECT a.AllowanceID, 'A'
    FROM   dbo.InvoiceAllowance a JOIN #Inv v ON v.InvoiceID = a.InvoiceID
    WHERE  NOT EXISTS (SELECT 1 FROM #Doc d WHERE d.DocID = a.AllowanceID);

    -- 衍生文件 (遞迴)
    WHILE 1 = 1
    BEGIN
        INSERT INTO #Doc (DocID, Kind)
        SELECT DISTINCT dd.DocID, 'D'
        FROM   dbo.DerivedDocument dd JOIN #Doc s ON s.DocID = dd.SourceID
        WHERE  NOT EXISTS (SELECT 1 FROM #Doc d WHERE d.DocID = dd.DocID);
        IF @@ROWCOUNT = 0 BREAK;
    END

    BEGIN TRY
        BEGIN TRANSACTION;

        /* 3-1 InvoiceItem 層 NO ACTION 子表 */
        DELETE x FROM dbo.InvoiceMail         x JOIN #Inv v ON v.InvoiceID = x.InvoiceID;
        DELETE x FROM dbo.InvoicePrintQueue   x JOIN #Inv v ON v.InvoiceID = x.InvoiceID;
        DELETE x FROM dbo.InvoicePaperRequest x JOIN #Inv v ON v.InvoiceID = x.InvoiceID;
        DELETE x FROM dbo.DocumentPostLog     x JOIN #Inv v ON v.InvoiceID = x.InvoiceID;

        /* 3-2 折讓層 NO ACTION 子表 */
        DELETE x FROM dbo.InvoiceAllowanceItemExtension x JOIN #Doc d ON d.DocID = x.AllowanceID;

        /* 3-3 CDS_Document 層 NO ACTION 子表 */
        DELETE x FROM dbo.DocumentReasonForRefusal x JOIN #Doc d ON d.DocID = x.DocID;
        DELETE x FROM dbo.DocumentProcessLog       x JOIN #Doc d ON d.DocID = x.DocID;
        DELETE x FROM dbo.DocumentReturn           x JOIN #Doc d ON d.DocID = x.DocID;
        DELETE x FROM center.DocumentFlowStep      x JOIN #Doc d ON d.DocID = x.DocID;
        DELETE x FROM dbo.SMSNotificationQueue     x JOIN #Doc d ON d.DocID = x.DocID;
        DELETE x FROM dbo.SMSNotificationLog       x JOIN #Doc d ON d.DocID = x.DocID;
        DELETE x FROM proc.ProcessRequestDocument  x JOIN #Doc d ON d.DocID = x.DocID;
        DELETE x FROM dbo.DerivedDocument          x JOIN #Doc d ON d.DocID = x.SourceID;

        /* 3-4 ExceptionLog 會被 CASCADE 刪除，先解除 ProcessRequest 對它的參照 */
        UPDATE pr SET pr.LogID = NULL
        FROM   proc.ProcessRequest pr
        JOIN   dbo.ExceptionLog el ON el.LogID = pr.LogID
        JOIN   #Doc d ON d.DocID = el.DocID;

        /* 3-5 先刪衍生文件、折讓單，再刪發票 (CASCADE 帶走其餘子表) */
        DELETE c FROM dbo.CDS_Document c JOIN #Doc d ON d.DocID = c.DocID WHERE d.Kind = 'D';
        DELETE c FROM dbo.CDS_Document c JOIN #Doc d ON d.DocID = c.DocID WHERE d.Kind = 'A';
        DELETE c FROM dbo.CDS_Document c JOIN #Doc d ON d.DocID = c.DocID WHERE d.Kind = 'I';
        SET @Rows = @@ROWCOUNT;

        COMMIT TRANSACTION;

        SET @Deleted += @Rows;
        PRINT N'Batch ' + CAST(@Batch AS nvarchar(10)) + N'：刪除發票 ' + CAST(@Rows AS nvarchar(10))
            + N' 張，累計 ' + CAST(@Deleted AS nvarchar(20));
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        DECLARE @Err nvarchar(4000) = N'Batch ' + CAST(@Batch AS nvarchar(10)) + N' 失敗並已 Rollback：' + ERROR_MESSAGE();
        RAISERROR(@Err, 16, 1);
        RETURN;
    END CATCH

    DELETE t FROM #Target t JOIN #Inv v ON v.InvoiceID = t.InvoiceID;
END

PRINT N'完成，共刪除發票 ' + CAST(@Deleted AS nvarchar(20)) + N' 張。';
GO
