/*=============================================================================
  結構異動：dbo.InvoiceAllowanceCancellation 新增 Indicator、OrderNo   (Microsoft SQL Server)
  -----------------------------------------------------------------------------
  用途：存放 Triumph 作廢折讓 CSV（介面規格 v7 第 4.4 節）的專案擴充欄位。
    * Indicator ← M 列第 9 欄 INDICATOR（分流註記：CR／EC／SU／OT／NO）
    * OrderNo   ← M 列第 10 欄 Data_ID（當次 SAP 作廢折讓單號，回覆檔原樣回傳）
  其他客戶不填這兩欄（NULL），行為不變。

  正式 DB 為 SQL Server Standard 版（無線上 DDL）：
    * 新欄位一律可為 NULL 且不設 DEFAULT，只改中繼資料，不重寫資料表。
    * 仍需取得 Sch-M 鎖；以 LOCK_TIMEOUT 避免長時間阻塞線上交易，逾時可直接重跑。
    * 可重複執行：欄位已存在時略過。
=============================================================================*/

SET XACT_ABORT ON;
SET LOCK_TIMEOUT 5000;   -- 5 秒拿不到鎖即放棄（錯誤 1222），稍後重跑即可
GO

IF COL_LENGTH(N'dbo.InvoiceAllowanceCancellation', N'Indicator') IS NULL
BEGIN
    ALTER TABLE dbo.InvoiceAllowanceCancellation ADD Indicator nvarchar(64) NULL;
    PRINT N'已新增 dbo.InvoiceAllowanceCancellation.Indicator';
END
GO

IF COL_LENGTH(N'dbo.InvoiceAllowanceCancellation', N'OrderNo') IS NULL
BEGIN
    ALTER TABLE dbo.InvoiceAllowanceCancellation ADD OrderNo nvarchar(64) NULL;
    PRINT N'已新增 dbo.InvoiceAllowanceCancellation.OrderNo';
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.extended_properties
               WHERE major_id = OBJECT_ID(N'dbo.InvoiceAllowanceCancellation')
                 AND minor_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.InvoiceAllowanceCancellation'), N'Indicator', 'ColumnId')
                 AND name = N'MS_Description')
    EXEC sys.sp_addextendedproperty @name = N'MS_Description', @value = N'分流註記（Triumph 作廢折讓 CSV 第9欄 INDICATOR）',
         @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'InvoiceAllowanceCancellation',
         @level2type = N'COLUMN', @level2name = N'Indicator';
GO

IF NOT EXISTS (SELECT 1 FROM sys.extended_properties
               WHERE major_id = OBJECT_ID(N'dbo.InvoiceAllowanceCancellation')
                 AND minor_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.InvoiceAllowanceCancellation'), N'OrderNo', 'ColumnId')
                 AND name = N'MS_Description')
    EXEC sys.sp_addextendedproperty @name = N'MS_Description', @value = N'作廢折讓單據號碼（Triumph 作廢折讓 CSV 第10欄 Data_ID，當次 SAP 作廢折讓單號）',
         @level0type = N'SCHEMA', @level0name = N'dbo', @level1type = N'TABLE', @level1name = N'InvoiceAllowanceCancellation',
         @level2type = N'COLUMN', @level2name = N'OrderNo';
GO
