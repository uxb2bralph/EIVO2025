# ProcessorUnit 自動更新

## 流程

```
publish-release.ps1 ──► WebHome\App_Data\ProcessorUnit\{manifest.json, ProcessorUnit-<版本>.zip}
                                       ▲
舊版 ── 啟動時及每 10 分鐘檢查 ─────────┘
   │ 下載 → 核對大小與 SHA-256 → 解壓至 _update\staging
   │ 啟動暫存目錄內的新版 exe（換版程式），等待就緒信號
   ▼ 舊版結束
換版程式：備份 → 覆蓋 → 啟動新版 → 確認新版完成啟動
   └─ 失敗：還原備份 → 重新啟動舊版
```

- **啟動時檢查**：每次啟動 `ProcessorUnit.exe`，在連線資料庫之前即檢查並換版；WebHome 無回應時最多等 30 秒即照常啟動，開始處理工作前會再檢查一次（同樣最多 30 秒）。由換版程式啟動的那一次略過，待啟動完成後才檢查。
- **不中斷工作**：`AutoUpdater` 在處理鏈最前端，處理鏈為循序執行，換版時沒有處理中的工作；長時間工作會讓換版延後到該工作完成。
- **新版無法執行**：收不到就緒信號，舊版不會結束。
- **新版啟動失敗**（當掉，或 120 秒內未完成啟動）：還原並重新啟動舊版。同一套件失敗 3 次後不再嘗試，直到發佈新套件。
- **不會覆蓋** `App_Data`、`logs`；安裝目錄中新版沒有的檔案也會保留。

## 發佈新版

```powershell
.\ProcessorUnit\publish-release.ps1 -WebHomePath G:\Project\PublishedWeb\EIVO2025
```

版本預設為目前時間（`yyyy.M.d.Hmm`），必須大於已發佈版本。WebHome 不需重新啟動。
要退回舊程式時，以舊的原始碼再發佈一次即可（版本號仍須較大）。

> `deploy.bat` 會保留站台的 `App_Data`；Visual Studio 的 FolderProfile 設有 `DeleteExistingFiles`，
> 以它部署 WebHome 後請確認套件仍在，必要時重新發佈。

## 首次導入

1. 部署含 `ProcessorUnitReleaseController` 的 WebHome。
2. 執行 `publish-release.ps1`。
3. 現有的 ProcessorUnit 尚無此功能，須**手動更新一次**：停止程式，將 zip 解壓覆蓋安裝目錄後重新啟動。

直接以 Visual Studio 或 `dotnet publish` 建置的版本為 1.0.0.0，視為開發建置，不會自動更新。

## 設定

ProcessorUnit（`App_Data\App.settings.json` 的 `ProcessorUnit.Properties`）：

| 設定 | 預設 | 說明 |
|------|------|------|
| `EIVOPortal` | `http://localhost:2598` | WebHome 網址 |
| `AutoUpdateEnabled` | `true` | 啟用自動更新 |
| `AutoUpdateIntervalMinutes` | `10` | 檢查間隔，最小 1 |
| `AutoUpdateAllowHttp` | `false` | 允許以 HTTP 連線至其他主機 |

WebHome（`WebHome.Properties`）：`ProcessorUnitReleasePath`，預設 `App_Data/ProcessorUnit`。

## 安全

- 下載的程式會直接執行，因此 `EIVOPortal` 不是本機時必須為 HTTPS，且憑證須受系統信任。SHA-256 只防止檔案損毀，不能取代 HTTPS。
- 端點以 `X-ProcessorUnit-Token` 標頭帶 `InstanceID`，須存在於 `proc.ProcessorUnit`，否則回 401。WebHome 與 ProcessorUnit 必須使用同一資料庫。
- 能寫入發佈目錄者即可在所有 ProcessorUnit 主機執行程式，請限制該目錄的寫入權限。

## 限制

- ProcessorUnit 的執行帳號須能寫入安裝目錄。
- 由 NSSM 等服務管理程式代管（程序結束即自動重啟）時，會與換版程式衝突，請設 `AutoUpdateEnabled=false`。
- 同一安裝目錄執行多個 ProcessorUnit 時不會換版。
- 經 `EIVOConsole pu` 執行時不啟用。

## 疑難排解

換版紀錄在安裝目錄的 `_update\update.log`，檢查與下載紀錄在 `logs`。
換版中途斷電而無法啟動時，將 `_update\backup` 的內容複製回安裝目錄。
要重新嘗試已停用的套件，刪除 `_update\failure.json`。
資料庫無法連線時啟動 ProcessorUnit，新版也會因此啟動失敗並計入失敗次數；若因此達到 3 次，請於資料庫恢復後刪除該檔。
