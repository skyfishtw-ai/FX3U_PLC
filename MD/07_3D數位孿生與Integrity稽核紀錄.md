# 3D 數位孿生（虛實同動）擴充與 Integrity Mode 稽核紀錄

## 1. 架構與實作項目

1. **本地 HTTP + WebSocket 伺服器（[TwinWebSocketServer.cs](file:///c:/Users/User/Desktop/antigavity%20_IDE/src/Fx3uPlcMonitor/Twin/TwinWebSocketServer.cs)、[TwinProtocolModels.cs](file:///c:/Users/User/Desktop/antigavity%20_IDE/src/Fx3uPlcMonitor/Twin/TwinProtocolModels.cs)）**
   - 以 `TcpListener` 監聽 `IPAddress.Loopback`（預設 `18300`，衝突時自動退回可用埠，免系統管理員權限）。
   - 提供 `wwwroot` 靜態檔案服務與 `/ws` RFC 6455 WebSocket 升級（`WebSocket.CreateFromStream`），支援 WebView2 與外部瀏覽器同時連線。
   - 以 `50 ms` 輪詢週期搭配即時事件推播 `TwinPlcStateSnapshot`（含 `X0~X17`、`Y0~Y17`、步進階段、工件顏色/材質/姿勢、計數與急停狀態），並接收前端 `forceY`/`toggleY` 指令交由 C# 端執行急停互鎖檢查後回傳 `TwinCommandAck`。

2. **Three.js 3D 機構場景（[index.html](file:///c:/Users/User/Desktop/antigavity%20_IDE/src/Fx3uPlcMonitor/wwwroot/index.html)、[twin.js](file:///c:/Users/User/Desktop/antigavity%20_IDE/src/Fx3uPlcMonitor/wwwroot/twin.js)、[twin.css](file:///c:/Users/User/Desktop/antigavity%20_IDE/src/Fx3uPlcMonitor/wwwroot/twin.css)）**
   - 使用本地預置之 [three.module.min.js](file:///c:/Users/User/Desktop/antigavity%20_IDE/src/Fx3uPlcMonitor/wwwroot/vendor/three/three.module.min.js) 與 [OrbitControls.js](file:///c:/Users/User/Desktop/antigavity%20_IDE/src/Fx3uPlcMonitor/wwwroot/vendor/three/OrbitControls.js)（透過 `importmap` 離線載入，零外部 CDN 依賴）。
   - 完整建立輸送帶與 11 滾輪整列排料軌道（`p0/p1/p2`、`R1/R2`）、感測站（`s0/s1/s2` 與頂料缸 `A`）、X-Z 機械手臂（`B/C/D` 與 `Y4` 姿勢翻轉氣壓缸）、`Y7` 黑色分流推桿、三色警示燈塔（`RL/YL/GL`）與紅黑/材質工件模型。
   - **無假計時器自演**：全檔零 `setInterval`/`setTimeout`，所有機構位置嚴格綁定 WebSocket `plcState` 幀目標進行平滑插值。

3. **WinForms WebView2 第四分頁與共用流程控制（[MainForm.cs](file:///c:/Users/User/Desktop/antigavity%20_IDE/src/Fx3uPlcMonitor/MainForm.cs)、[TwinWebViewControl.cs](file:///c:/Users/User/Desktop/antigavity%20_IDE/src/Fx3uPlcMonitor/Controls/TwinWebViewControl.cs)、[SequenceFlowControl.cs](file:///c:/Users/User/Desktop/antigavity%20_IDE/src/Fx3uPlcMonitor/Controls/SequenceFlowControl.cs)）**
   - `tabMain` 四分頁依序為：`基本 I/O 監控`、`機丙第五題`、`動作流程與動作 Log`、`3D 數位孿生（虛實同動）`（WebView2 + 外部瀏覽器開啟按鈕 + 即時 WS 雙向封包紀錄）。
   - 跨執行緒 UI 更新統一採用 `Invoke(...)`，零 `BeginInvoke`。

---

## 2. Development Integrity Mode 稽核結果

- **編譯與單元測試（`dotnet test`）**：75 項測試全數通過（75/75 Passed，含 [TwinWebSocketServerTests.cs](file:///c:/Users/User/Desktop/antigavity%20_IDE/tests/Fx3uPlcMonitor.Tests/TwinWebSocketServerTests.cs) 端對端 HTTP/WebSocket 延遲與互鎖測試）。
- **無頭瀏覽器 3D 渲染實測（`msedge.exe --headless=new` + WebGL + CDP）**：
  - `console error = 0`、`page error = 0`、`sceneReady = true`、`wsConnected = true`、`Canvas 1414x760`。
- **WebSocket 雙向封包實測紀錄樣本**：
  - `ping` -> `pong` 延遲 `6 ms`
  - 手動 `forceY Y0(0) -> ON` -> `commandAck accepted=True`
  - 軟體急停觸發後點擊 `Y3`：`forceY Y3(3) -> ON` -> `commandAck accepted=False msg="急停狀態中，所有手動輸出已鎖定。"`
