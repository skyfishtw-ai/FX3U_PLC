# Swarm 平行擴充「機電整合丙級第五題（Q2 / E5）」實作與驗證紀錄

## 1. Swarm 團隊分工與執行過程

依據 [E5.txt](file:///c:/Users/User/Desktop/antigavity%20_IDE/%E9%9C%80%E6%B1%82/E5.txt)、[E5_IO_table.png](file:///c:/Users/User/Desktop/antigavity%20_IDE/%E9%9C%80%E6%B1%82/E5_IO_table.png) 與 [04.流程圖.png](file:///c:/Users/User/Desktop/antigavity%20_IDE/%E9%9C%80%E6%B1%82/04.%E6%B5%81%E7%A8%8B%E5%9C%96.png)，以 Swarm 四位成員平行協作完成擴充：

1. **`@plc-mapping`（核心點位與狀態機）**
   - 因初始模型額度上限（429）切換至 `Gemini 4 Hydrogen (Medium)` 後完成建立並於看板（#5）公佈公開介面：
   - [MechatronicsQ2Map.cs](file:///c:/Users/User/Desktop/antigavity%20_IDE/src/Fx3uPlcMonitor/Station5/MechatronicsQ2Map.cs)：封裝 `X0_a0`~`X17_EMS (NC)` 與 `Y0_A`~`Y17_GL` 常數及中文描述對照。
   - [Q2StateMachine.cs](file:///c:/Users/User/Desktop/antigavity%20_IDE/src/Fx3uPlcMonitor/Station5/Q2StateMachine.cs)：實作三種工件判別（圓形鋁料(輕) `s1=1,s2=0 -> Slot0_P0`、方形塑料(中) `s1=1,s2=1 -> Slot3_P2` / 換位 `Slot2_P1`、方形鋁料(重) `s1=0,s2=1 -> Slot2_P1` / 換位 `Slot3_P2`）、手動 / 自動（單一／連續／指定換位） / 原點復歸（`YL` `0.5s` 閃爍），以及急停保持夾持不掉落、未解除前 `ST/RST` 無效、解除後須先原點復歸才可重啟之互鎖。
   - [MockFx3uClient.cs](file:///c:/Users/User/Desktop/antigavity%20_IDE/src/Fx3uPlcMonitor/Communication/MockFx3uClient.cs)：實作 `IFx3uPlcClient`，支援投入三種測試工件、面板開關模擬與氣壓缸／格位極限動態回饋。

2. **`@winform-ui`（WinForms 介面綁定與跨執行緒 `Invoke`）**
   - 修改 [MainForm.cs](file:///c:/Users/User/Desktop/antigavity%20_IDE/src/Fx3uPlcMonitor/MainForm.cs)、[MainForm.Designer.cs](file:///c:/Users/User/Desktop/antigavity%20_IDE/src/Fx3uPlcMonitor/MainForm.Designer.cs) 與 [Station5Control.cs](file:///c:/Users/User/Desktop/antigavity%20_IDE/src/Fx3uPlcMonitor/Controls/Station5Control.cs)（#7）：
   - 分頁一（`tabBasicIo`）保留 32 顆燈號與 16 顆強制輸出按鈕（附點位 ToolTip 與急停互鎖）。
   - 分頁二（`tabStation5`）對接 `MechatronicsQ2Map`、`Q2StateMachine` 與 `MockFx3uClient`，顯示顏色/材質、姿勢/夾持狀態、步進階段、良品/分流及各格位計數，並提供手動/自動/原點復歸、雙重急停與投入三種工件測試區。
   - 移除所有 `BeginInvoke`，全專案跨執行緒 UI 更新皆經 `!IsDisposed && !Disposing && IsHandleCreated && InvokeRequired` 檢查後呼叫 `Invoke(...)`。

3. **`@qa-test`（單元測試）**
   - 建立 [Q2StateMachineTests.cs](file:///c:/Users/User/Desktop/antigavity%20_IDE/tests/Fx3uPlcMonitor.Tests/Q2StateMachineTests.cs)（#6），覆蓋 `MechatronicsQ2Map`、三種工件分類與換位計數、`MockFx3uClient` 物理聯動，以及實體 `X17(NC)=OFF`／軟體急停中斷與原點復歸互鎖。

4. **`@verifier`（看板交叉比對與建置測試）**
   - 於看板發現並協同修正兩項問題：
     1. 修正 `Q2StateMachineTests.cs` 7 處 `ReadY0ToX17()` 拼寫錯誤為 `ReadY0ToY17()`（#8 → #9）。
     2. 發現 `MockFx3uClient.ReadX0ToX17()` 每次讀取皆推進物理步進，導致 `MainForm.PollOnceAsync` 與測試輔助函式在 `ForceY` 後額外多讀一次 X 會跳過 `p1` 格位 2；由 `@winform-ui` 與 `@qa-test` 同步修正（#10 → #11、#12）。

---

## 2. 最終建置與測試驗證結果

執行指令：

```powershell
dotnet test Fx3uPlcMonitor.sln --verbosity minimal
```

- **建置結果**：Debug 組態建置成功（0 個警告、0 個錯誤）。
- **測試結果**：總計 **70 項測試，通過 70 項，失敗 0 項，略過 0 項**（耗時 `44 ms`）。
