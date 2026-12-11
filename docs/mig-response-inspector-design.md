# MIGResponseInspector 設計原理說明

> **適用範圍**：`InvoiceClient` 取回 MIG 回傳檔的背景任務，以及由它抽出的共用元件
> **關鍵檔案**：
> - 客戶端：`InvoiceClient/Agent/MIGResponseInspector.cs`、`InvoiceClient/Agent/AckPull/AckPullReceiver.cs`、`InvoiceClient/Agent/AckPull/QuarantineStore.cs`、`InvoiceClient/Agent/InvoiceServerInspector.cs`、`InvoiceClient/Agent/POSHelper/POSReady.cs`
> - 伺服器：`TaskCenter/Controllers/InvoiceDataController.cs`（`RetrieveMIGResponseAsync`）
> - 資料模型：`ModelCore.EF/Models/ViewModel/CommonViewModel.cs`（`MIGResponseViewModel`、`MIGContent`）
>
> **相關文件**：[server-inspector-design.md](server-inspector-design.md)（ServerInspector 繼承鏈與排程）
> **版本**：1.0（2026-12-11）

---

## 1. 定位

`MIGResponseInspector` 是客戶端代理程式（InvoiceClient）的**背景輪詢任務**。它定期向 TaskCenter 取回「待回傳 MIG」的單據，把 MIG XML 寫到客戶端本機目錄，讓營業人自己的系統接手處理。

```
ServerInspector
  └─ InvoiceServerInspector    ← 排程引擎 InvokeService
       └─ POSReady              ← 本機設定 Settings.MIGResponse（預設 {LogPath}/MIGResponse）
            └─ MIGResponseInspector
```

- `StartUp()` 呼叫 `InvokeService(ReceiveMIGAsync)`，由排程每 `AutoInvServiceInterval` 分鐘（預設 30 分鐘）執行一輪。
- `UIConfigType = null`：純背景任務，沒有設定畫面。

## 2. 伺服器端資料來源

端點：`POST {TaskCenterUrl}/InvoiceData/RetrieveMIGResponse?keyID={AgentToken}`

- 佇列：`[proc].DataProcessQueue`，條件為 `StepID = 回傳MIG`。
- 範圍：以 `GetInvoiceByAgent` / `GetAllowanceByAgent` 限定為呼叫者（Agent）的單據。
- 每批最多 `MAX_ITEMS = 100` 筆；MIG XML 在回應時才即時產生。

每筆 `MIGContent`：

| 欄位 | 說明 |
|---|---|
| `DocID` | 佇列鍵值，也是確認用的鍵 |
| `DocDate` | 單據日期，決定存放目錄 |
| `No` | 發票號碼或折讓單號，決定檔名 |
| `ReceiptNo` | 賣方統編，決定存放目錄 |
| `MIG` | MIG XML 內容 |

伺服器會把多個 ProcessType 歸成同一類：

| 客戶端請求 | 伺服器實際讀取的佇列 | 產生 MIG |
|---|---|---|
| F0401 / A0401 | F0401 | `CreateF0401()` |
| F0501 / C0501 / A0501 | F0501 | `CreateF0501()` |
| G0401 / D0401 / B0401 | G0401 | `CreateG0401()` |
| G0501 / D0501 / B0501 | G0501 | 折讓作廢 |

> 客戶端 `_ActionType` 依序是 F0401、F0501、G0401、G0501，之後才是各別名類型。主類型會先把佇列取完，所以別名類型的請求通常回空集合，檔案也都放在主類型的目錄下。

## 3. 核心協定：下一次請求時確認上一批

```
Client                                        TaskCenter
  │ POST {ProcessType, LastReceivedKey = null}      │
  │ ──────────────────────────────────────────────▶ │ 取最多 100 筆
  │ ◀────────────────────────────────────────────── │ Items[...]
  │ 逐筆寫檔                                         │
  │ POST {ProcessType, LastReceivedKey = [DocID…]}  │
  │ ──────────────────────────────────────────────▶ │ 先 DELETE 上一批佇列
  │ ◀────────────────────────────────────────────── │ 再回下一批（或空）
  │ Items 為空 → 換下一個 ProcessType               │
```

| 性質 | 說明 |
|---|---|
| **確認時機** | 寫檔成功後，下一次請求把 `DocID` 放進 `LastReceivedKey` 帶回，伺服器這時才刪除佇列。 |
| **傳送語意** | 至少一次：未確認的項目下一輪會重送。 |
| **冪等性** | 檔名固定為 `{No}.xml`，重送只會覆寫同一個檔案。 |
| **分頁** | 「刪除已確認的，再取前 100 筆」，不使用 offset。 |
| **結束** | 回空集合時結束。最後一批也會被確認，因為帶著鍵值的那次請求就是回空的那次。 |

## 4. 本機存放結構

```
{MIGResponse}/{ReceiptNo | 0000000000}/{yyyyMMdd}/{ProcessType}/{No}.xml
{MIGResponse}/_Failed/{ProcessType}/{DocID}-{No}-{yyyyMMddHHmmssfff}.txt   ← 隔離的壞資料
```

- 依賣方統編、單據日期、類型分目錄，多個營業人可以共用一台代理程式。
- 檔名中的非法字元換成 `_`；`No` 為 null 時改用 `DocID`。
- 存成不帶 BOM 的 UTF-8。
- `Replace(".0000000+08:00", "")` 是字串層級的修補，把時間格式改成 MIG 規格要的樣子。

## 5. 錯誤處理規則

| 情況 | 處理 | 是否確認 |
|---|---|---|
| HTTP 非 2xx（401、500 等） | 記 Warn，結束此類型，留待下一輪排程；**不在迴圈內重試** | 否 |
| 連線錯誤、JSON 解析錯誤 | 記 Error，結束此類型 | 否 |
| 單筆 MIG 為空或不是合法 XML | 原始內容存到 `_Failed`，記 Warn | **是**（佇列繼續前進） |
| 寫檔時發生 IO 或權限錯誤 | 記 Error，整批不確認，結束此類型 | 否（下一輪整批重送） |
| 本批沒有任何可確認的 `DocID` | 記 Warn，結束 | — |
| 伺服器回的仍是剛確認過的同一批 | 記 Warn，結束（代表刪除沒生效） | — |

設計重點：

1. **不可在迴圈內重試 HTTP 失敗。** 舊版遇到非 2xx 時沒有跳出 while，token 失效或伺服器產生 MIG 出錯時，會無間斷地打伺服器。
2. **壞資料要隔離，不可讓整批失敗。** 舊版只要一筆 `MIG` 為 null 就讓整批無法確認，伺服器每次回同樣的前 100 筆，這個類型的佇列永遠前進不了。
3. **分清「資料問題」和「環境問題」。** 資料有問題時，重送也不會變好，所以隔離後確認；環境有問題時，重送可能會成功，所以不確認。
4. **隔離後不會自動重送。** 確認後伺服器就會刪除佇列。要補件時，從 `_Failed` 或 log 找到 DocID，再到後台「下載MIG檔案」重新取得。

## 6. 排程：避免 async void

`InvokeService(Action)` 會在工作結束後才開始計算下一輪間隔，並記錄例外。但如果傳入 `async () => ...`，lambda 會變成 async void：

- `Task.Run` 在第一個 `await` 就算結束，下一輪間隔變成從「開始」起算，一輪跑太久時會有兩輪同時執行。
- try 區塊外的例外沒人接，可能讓整個程序崩潰。

因此 `InvoiceServerInspector` 新增 `InvokeService(Func<Task>)` 多載，內部會同步等待工作完成。非同步任務一律直接傳方法群組：

```csharp
public override void StartUp()
{
    InvokeService(ReceiveMIGAsync);   // 解析到 Func<Task> 多載
}
```

## 7. 共用元件

### 7.1 `AckPullReceiver<TRequest, TResponse, TItem>`

位置：`InvoiceClient/Agent/AckPull/AckPullReceiver.cs`

第 3、5 節的協定和錯誤處理規則都封裝在這裡。呼叫端只要提供：

| 參數 | 說明 |
|---|---|
| `name` | log 用的名稱 |
| `apiUrl` | 拉取端點 |
| `buildRequest(int[]? ackKeys)` | 依待確認鍵值建立請求（第一次為 null） |
| `itemsOf(TResponse)` | 從回應取出本批項目 |
| `keyOf(TItem)` | 取出確認鍵值；null 表示這筆無法確認 |
| `store(TItem)` | 寫入單筆，**必須冪等**；資料有問題時自行隔離後正常返回，環境有問題時拋出例外 |

`RunAsync()` 會一直執行到佇列取完或遇到錯誤，並回傳這次寫入的筆數。

MIGResponseInspector 的用法：

```csharp
foreach (var processType in _ActionType)
{
    var receiver = new AckPullReceiver<MIGResponseViewModel, MIGResponseViewModel, MIGContent>(
        name: $"MIG {processType}",
        apiUrl: apiUrl,
        buildRequest: ackKeys => new MIGResponseViewModel
        {
            KeyID = ServerInspector.ServiceInfo.AgentToken,
            ProcessType = processType,
            LastReceivedKey = ackKeys,
        },
        itemsOf: result => result.Items,
        keyOf: item => item.DocID,
        store: item => StoreMIG(processType, item));

    await receiver.RunAsync();
}
```

### 7.2 `QuarantineStore`

位置：`InvoiceClient/Agent/AckPull/QuarantineStore.cs`

`Save(baseDir, category, fileStem, content, reason)` 會把原始內容寫到 `{baseDir}/_Failed/{category}/{fileStem}-{時間}.txt`，記一筆 Warn，並回傳路徑。在 `store` 裡發現資料有問題時呼叫它，然後正常返回。

### 7.3 新任務套用這個協定的條件

- 伺服器有一個佇列，而且可以「收到確認鍵值後刪除，再回下一批」。
- 每筆項目都有穩定的整數鍵值。
- 客戶端寫檔是冪等的（固定檔名或可覆寫）。

不符合時（例如 `ProcessTaskResponseInspector` 是逐筆「下載 → 寫檔 → 確認」），請改用兩階段的逐筆協定，見第 8 節。

## 8. 相關：ProcessTaskResponseInspector 的兩階段確認

處理結果回應原本由伺服器 `CommitProcessResponse` **先刪除通知再回傳檔案**，客戶端寫檔失敗時，這份回應檔就收不回來了。現在改成和 MIG 同樣的「寫好才確認」原則：

1. `POST InvoiceData/DownloadProcessResponse`：只回傳檔案，不刪除通知；找不到通知或檔案時回 204。
2. 客戶端寫檔成功（或收到 204）後，呼叫 `POST InvoiceData/CommitProcessResponse?ackOnly=true` 刪除通知。
3. 伺服器回 404（還沒部署新端點）時，客戶端退回舊的單段流程。不帶 `ackOnly` 的舊版客戶端行為不變。

失敗通知（`NotifyRequestException` / `CommitProcessException`）原本就是寫好才確認；客戶端改成逐筆處理錯誤，回寫失敗時不送 Commit，下一輪再取。

## 9. 已知待處理事項

| 項目 | 說明 |
|---|---|
| 確認刪除未驗證歸屬 | `RetrieveMIGResponse` 的 `deleteMIG` 只用 `DocID + StepID` 刪除，沒有檢查這筆單據屬於哪個 Agent。 |
| `CheckAuth` 在沒有 KeyID 時不驗證 | 沒帶 `KeyID` 時，`AgentID` 直接使用請求內容裡的值，影響 InvoiceData 底下的多個端點。 |
| 別名類型重複查詢 | `_ActionType` 中的 7 個別名類型幾乎都回空集合，可以考慮移除。 |
| 時間格式字串修補 | `.0000000+08:00` 的 Replace 應改在 MIG 產生端處理。 |
