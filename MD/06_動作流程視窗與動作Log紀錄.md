# 動作流程視窗與動作 Log 擴充紀錄

## 1. 新增功能說明

1. **獨立動作流程視窗（[SequenceFlowForm.cs](file:///c:/Users/User/Desktop/antigavity%20_IDE/src/Fx3uPlcMonitor/Forms/SequenceFlowForm.cs)）**
   - 可由 [MainForm.cs](file:///c:/Users/User/Desktop/antigavity%20_IDE/src/Fx3uPlcMonitor/MainForm.cs) 頂部工具列「**動作流程 / Log**」按鈕或 [Station5Control.cs](file:///c:/Users/User/Desktop/antigavity%20_IDE/src/Fx3uPlcMonitor/Controls/Station5Control.cs)「**動作流程 / Log 視窗**」按鈕開啟（非強制回應視窗，可與主視窗並排顯示）。
   - 透過 [Q2WorkflowCatalog.cs](file:///c:/Users/User/Desktop/antigavity%20_IDE/src/Fx3uPlcMonitor/Station5/Q2WorkflowCatalog.cs) 完整條列四種模式全部步驟：
     1. **賦歸流程（原點復歸）**：`待復歸` → `Step 23`（夾爪開 D- / 上升 / 黃燈閃爍） → `Step 24`（水平縮回 B-） → `Step 25`（整列盤退回 p0） → `Step 26`（原點確認） → `Step 01`（原點待機）
     2. **單一循環**：`Step 01` ~ `Step 15`（含頂料判別、手臂夾取、依料件移動至格位、放料與回歸原點計數）
     3. **連續循環**：`Step 01` ~ `Step 15` + `Step 15+`（連續/換位待機等待下一工件）
     4. **指定功能（換位）**：`Step 01` ~ `Step 15+`（`Step 09` 明確標示換位規則：方形塑料 → 格位 2 `p1`、方形鋁料 → 格位 3 `p2`）

2. **目前所在步驟即時標示**
   - 視窗頂部狀態列即時顯示「目前模式徽章」、「目前所在步驟（`Step` 編號與動作名稱）」與「工件／姿勢／計數摘要」。
   - 步驟清單內即時將目前步驟高亮顯示為 `▶ 目前步驟`（已完成標示 `✓ 已完成`，待執行標示 `○ 待執行`，急停中斷標示 `⚠ 急停中斷`），並支援自動切換與捲動至目前執行模式分頁。

3. **獨立動作 Log**
   - 與底層 Hex 通訊封包紀錄分離，專門記錄時間戳記之操作請求、步驟切換（`[步驟切換]`）、氣壓缸／馬達／燈號輸出動作（`[輸出動作]`）、計數完成（`[計數統計]`）與急停／互鎖事件。
   - `MainForm` 會保留最近 1000 筆動作 Log 緩衝，即使執行中途才開啟流程視窗亦可完整檢視既有動作紀錄，並提供清除與自動捲動功能。

---

## 2. 建置與測試驗證

執行 `dotnet build Fx3uPlcMonitor.sln --no-incremental` 與 `dotnet test Fx3uPlcMonitor.sln --no-build --verbosity normal`：
- **建置結果**：`0 個警告、0 個錯誤`
- **測試結果**：總計 **71 項測試全數通過（71/71 Passed）**（含新增 `Q2WorkflowCatalog_AllFourModes_CoverAllRunningPhasesAndOrder` 驗證四模式步驟完整性與階段對應）。
