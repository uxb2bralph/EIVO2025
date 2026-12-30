/*==============================================================================
  目的：UserProfile.Password2 改存加鹽 PBKDF2 雜湊（約 87 字元），欄位由 nvarchar(64) 加長為 nvarchar(256)

  執行順序：
    1. 執行本腳本（與舊版程式相容，可先於部署執行）
    2. 同時部署 WebHome 與 TaskCenter；使用者登入成功時自動升級為新雜湊
       ※ 開始寫入新雜湊後，舊版程式無法驗證這些帳號，不可直接退回舊版
    3. EIVOConsole pwd       統計尚未轉換的舊密碼（不寫入）
       EIVOConsole pwd run   批次轉換未登入帳號，並清除可逆的 Password 欄位
    4. 執行下方第 2 段確認 LegacyMd5、ReversiblePassword 皆為 0

  PBKDF2 無法以 T-SQL 計算，故第 3 步由程式執行。
  加長 nvarchar 只異動中繼資料，不重寫資料列；但需短暫取得 Sch-M 鎖，逾時請重跑。
==============================================================================*/
USE [EIVO03]
GO

/*------------------------------------------------------------------------------
  1. 加長欄位（可重複執行）；COL_LENGTH 為位元組數，nvarchar(256) = 512
------------------------------------------------------------------------------*/
SET LOCK_TIMEOUT 5000;
IF COL_LENGTH('dbo.UserProfile', 'Password2') BETWEEN 0 AND 511
BEGIN
    ALTER TABLE [dbo].[UserProfile] ALTER COLUMN [Password2] [nvarchar](256) NULL;
END
SET LOCK_TIMEOUT -1;
GO

/*------------------------------------------------------------------------------
  2. 轉換進度（只有統計，不輸出密碼資料）
------------------------------------------------------------------------------*/
SELECT  COUNT(*) AS Total,
        SUM(CASE WHEN Password2 LIKE 'P1$%' THEN 1 ELSE 0 END) AS Pbkdf2,
        SUM(CASE WHEN Password2 LIKE 'M1$%' THEN 1 ELSE 0 END) AS WrappedMd5,
        SUM(CASE WHEN Password2 <> '' AND Password2 NOT LIKE 'P1$%' AND Password2 NOT LIKE 'M1$%' THEN 1 ELSE 0 END) AS LegacyMd5,
        SUM(CASE WHEN [Password] <> '' THEN 1 ELSE 0 END) AS ReversiblePassword
FROM    dbo.UserProfile;
GO
