import * as THREE from 'three';
import { OrbitControls } from '/vendor/three/OrbitControls.js';

// ============================================================================
// 常數與點位定義（嚴格對齊 MechatronicsQ2Map 與 TwinProtocolModels）
// ============================================================================
const X_INDEX = Object.freeze({
  a0: 0,
  b1: 1,
  b0: 2,
  c1: 3,
  c0: 4,
  p0: 5,
  p1: 6,
  p2: 7,
  s0: 8,
  s1: 9,
  s2: 10,
  cos1: 11,
  cos2L: 12,
  cos2R: 13,
  stRst: 14,
  ems: 15
});

const Y_INDEX = Object.freeze({
  A: 0,
  B_PLUS: 1,
  B_MINUS: 2,
  C: 3,
  FLIP: 4,
  R1: 5,
  R2: 6,
  DIVERT_PUSH: 7,
  D_PLUS: 8,
  D_MINUS: 9,
  RL: 13,
  YL: 14,
  GL: 15
});

const HUD_X_SENSORS = Object.freeze([
  { index: X_INDEX.a0, label: 'X0 a0' },
  { index: X_INDEX.b1, label: 'X1 b1' },
  { index: X_INDEX.b0, label: 'X2 b0' },
  { index: X_INDEX.c1, label: 'X3 c1' },
  { index: X_INDEX.c0, label: 'X4 c0' },
  { index: X_INDEX.p0, label: 'X5 p0' },
  { index: X_INDEX.p1, label: 'X6 p1' },
  { index: X_INDEX.p2, label: 'X7 p2' },
  { index: X_INDEX.s0, label: 'X10 s0' },
  { index: X_INDEX.s1, label: 'X11 s1' },
  { index: X_INDEX.s2, label: 'X12 s2' },
  { index: X_INDEX.ems, label: 'X17 EMS', isEms: true }
]);

// 手動 Y 控制按鈕：Y0~Y7 (0..7)、Y10~Y11 (8..9)、Y15~Y17 (13..15)
const HUD_Y_CONTROLS = Object.freeze([
  { index: 0, addr: 'Y0', name: 'A 頂料缸下降' },
  { index: 1, addr: 'Y1', name: 'B+ 水平缸前進' },
  { index: 2, addr: 'Y2', name: 'B- 水平缸後退' },
  { index: 3, addr: 'Y3', name: 'C 垂直缸下降' },
  { index: 4, addr: 'Y4', name: '姿勢翻轉氣壓缸' },
  { index: 5, addr: 'Y5', name: 'R1 整列盤前進' },
  { index: 6, addr: 'Y6', name: 'R2 整列盤後退' },
  { index: 7, addr: 'Y7', name: '黑色分流推桿' },
  { index: 8, addr: 'Y10', name: 'D+ 夾爪閉合' },
  { index: 9, addr: 'Y11', name: 'D- 夾爪打開' },
  { index: 13, addr: 'Y15', name: 'RL 紅燈', lampClass: 'y-lamp-red' },
  { index: 14, addr: 'Y16', name: 'YL 黃燈' },
  { index: 15, addr: 'Y17', name: 'GL 綠燈', lampClass: 'y-lamp-green' }
]);

const MODE_LABELS = Object.freeze({
  SingleCycle: '單一循環',
  ContinuousCycle: '連續循環',
  SpecialSwap: '指定換位'
});

const SLOT_LABELS = Object.freeze({
  0: '格位 0 (p0)',
  2: '格位 2 (p1)',
  3: '格位 3 (p2)'
});

// 機構座標常數
const POS = Object.freeze({
  TRAY_Z: -1.7,
  FEED_Z: 2.25,
  SLOT_STEP_X: 1.9, // 格位0 -> 0, 格位2(p1) -> -1.9, 格位3(p2) -> -3.8
  SLIDE_B0_Z: -1.7,
  SLIDE_B1_Z: 2.25,
  COL_UP_Y: 2.75,
  COL_DOWN_Y: 1.62,
  CYL_A_UP_Y: 2.15,
  CYL_A_DOWN_Y: 1.48,
  PUSHER_RETRACT_Z: -3.28,
  PUSHER_EXTEND_Z: -2.28
});

// ============================================================================
// 狀態儲存與唯讀除錯物件 window.__twinDebug
// ============================================================================
const runtimeState = {
  wsConnected: false,
  wsConnecting: false,
  lastPacketTime: null,
  rxCount: 0,
  txCount: 0,
  lastAck: null,
  lastState: null,
  sceneReady: false,
  wsRttMs: null,
  lastReconnectAttemptMs: -9999,
  lastPingSentPerfMs: 0,
  lastFramePerfMs: performance.now()
};

const debugFacade = {};
Object.defineProperties(debugFacade, {
  wsConnected: { enumerable: true, get: () => runtimeState.wsConnected },
  lastPacketTime: { enumerable: true, get: () => runtimeState.lastPacketTime },
  rxCount: { enumerable: true, get: () => runtimeState.rxCount },
  txCount: { enumerable: true, get: () => runtimeState.txCount },
  lastAck: { enumerable: true, get: () => runtimeState.lastAck },
  lastState: { enumerable: true, get: () => runtimeState.lastState },
  sceneReady: { enumerable: true, get: () => runtimeState.sceneReady }
});
Object.freeze(debugFacade);
Object.defineProperty(window, '__twinDebug', {
  value: debugFacade,
  writable: false,
  configurable: false
});

// ============================================================================
// DOM 參照與 HUD 初始化
// ============================================================================
const dom = {
  viewport: document.getElementById('viewport'),
  emsBanner: document.getElementById('ems-banner'),
  emsReason: document.getElementById('ems-reason'),
  modeBadge: document.getElementById('mode-badge'),
  sourceBadge: document.getElementById('source-badge'),
  wsDot: document.getElementById('ws-dot'),
  wsStatusText: document.getElementById('ws-status-text'),
  pollLatency: document.getElementById('poll-latency'),
  wsRtt: document.getElementById('ws-rtt'),
  pktCounters: document.getElementById('pkt-counters'),
  btnReconnect: document.getElementById('btn-reconnect'),
  btnResetCam: document.getElementById('btn-reset-cam'),
  stepText: document.getElementById('step-text'),
  phaseCode: document.getElementById('phase-code'),
  wpSwatch: document.getElementById('wp-swatch'),
  wpMaterial: document.getElementById('wp-material'),
  wpColor: document.getElementById('wp-color'),
  wpPosture: document.getElementById('wp-posture'),
  wpSlot: document.getElementById('wp-slot'),
  gripperState: document.getElementById('gripper-state'),
  cntGood: document.getElementById('cnt-good'),
  cntDivert: document.getElementById('cnt-divert'),
  cntSlot0: document.getElementById('cnt-slot0'),
  cntSlot2: document.getElementById('cnt-slot2'),
  cntSlot3: document.getElementById('cnt-slot3'),
  cntTotal: document.getElementById('cnt-total'),
  xSensorGrid: document.getElementById('x-sensor-grid'),
  ackBanner: document.getElementById('ack-banner'),
  hoverHint: document.getElementById('hover-hint'),
  yControlsGrid: document.getElementById('y-controls-grid'),
  packetLog: document.getElementById('packet-log')
};

const xChipElements = new Map();
const yButtonElements = new Map();

function initHudControls() {
  for (const sensor of HUD_X_SENSORS) {
    const chip = document.createElement('div');
    chip.className = 'x-chip';
    chip.dataset.pointIndex = String(sensor.index);
    const dot = document.createElement('span');
    dot.className = 'chip-dot';
    const text = document.createElement('span');
    text.textContent = sensor.label;
    chip.append(dot, text);
    dom.xSensorGrid.appendChild(chip);
    xChipElements.set(sensor.index, { chip, isEms: Boolean(sensor.isEms) });
  }

  for (const item of HUD_Y_CONTROLS) {
    const btn = document.createElement('button');
    btn.type = 'button';
    btn.id = `btn-y-${item.index}`;
    btn.className = `y-btn ${item.lampClass || ''}`.trim();
    btn.dataset.pointIndex = String(item.index);
    btn.dataset.plcAddr = item.addr;

    const led = document.createElement('span');
    led.className = 'y-led';

    const textWrap = document.createElement('span');
    textWrap.className = 'y-btn-text';

    const addrSpan = document.createElement('span');
    addrSpan.className = 'y-btn-addr';
    addrSpan.textContent = item.addr;

    const nameSpan = document.createElement('span');
    nameSpan.className = 'y-btn-name';
    nameSpan.textContent = item.name;

    textWrap.append(addrSpan, nameSpan);
    btn.append(led, textWrap);
    btn.addEventListener('click', () => {
      const currentY = Boolean(runtimeState.lastState?.y?.[item.index]);
      sendForceY(item.index, !currentY, `${item.addr} (${item.name})`);
    });

    dom.yControlsGrid.appendChild(btn);
    yButtonElements.set(item.index, btn);
  }
}

function appendPacketLog(kind, text) {
  const line = document.createElement('div');
  line.className = `pkt-line ${kind === 'TX' ? 'pkt-tx' : kind === 'ERR' ? 'pkt-err' : 'pkt-rx'}`;
  const now = new Date();
  const hh = String(now.getHours()).padStart(2, '0');
  const mm = String(now.getMinutes()).padStart(2, '0');
  const ss = String(now.getSeconds()).padStart(2, '0');
  line.textContent = `[${hh}:${mm}:${ss}] ${kind}: ${text}`;
  dom.packetLog.prepend(line);
  while (dom.packetLog.children.length > 8) {
    dom.packetLog.removeChild(dom.packetLog.lastChild);
  }
}

function updateCounterDisplay() {
  dom.pktCounters.textContent = `${runtimeState.rxCount} / ${runtimeState.txCount}`;
}

function setWsStatus(state, label) {
  dom.wsDot.className = `status-dot ${
    state === 'online' ? 'dot-online' : state === 'connecting' ? 'dot-connecting' : 'dot-offline'
  }`;
  dom.wsStatusText.textContent = label;
}

// ============================================================================
// Three.js 3D 場景建構
// ============================================================================
let renderer = null;
let scene = null;
let camera = null;
let controls = null;

const interactiveMeshes = [];
const raycaster = new THREE.Raycaster();
const pointerNdc = new THREE.Vector2();
let hoveredTarget = null;
let pointerDownPos = null;

// 3D 機構節點參考
const rig = {
  beltTexture: null,
  rollers: [],
  trayGroup: null,
  slotMarkers: {},
  slotTokens: { 0: [], 2: [], 3: [] },
  trayLimitLeds: {},
  cylARod: null,
  cylALed: null,
  sensorBeams: {},
  slideBGroup: null,
  slideLimitLeds: {},
  colCGroup: null,
  postureFlipGroup: null,
  jawLeft: null,
  jawRight: null,
  gripperCoilLeds: {},
  divertPusherRod: null,
  towerLamps: {},
  workpieceGroup: null,
  workpieceRoundMesh: null,
  workpieceBoxMesh: null,
  workpieceStripeMesh: null,
  workpieceMatSilver: null,
  workpieceMatPlastic: null,
  workpieceMatStripe: null
};

// 平滑目標值（完全由 WebSocket plcState 決定）
const poseTargets = {
  trayX: 0,
  cylAY: POS.CYL_A_UP_Y,
  slideBZ: POS.SLIDE_B0_Z,
  colCY: POS.COL_UP_Y,
  flipAngle: 0,
  jawOffset: 0.34,
  pusherZ: POS.PUSHER_RETRACT_Z
};

function makeSignTexture(text, bgHex, fgHex, subText = '') {
  const canvas = document.createElement('canvas');
  canvas.width = 256;
  canvas.height = 96;
  const ctx = canvas.getContext('2d');
  ctx.fillStyle = bgHex;
  ctx.fillRect(0, 0, canvas.width, canvas.height);
  ctx.strokeStyle = 'rgba(255,255,255,0.45)';
  ctx.lineWidth = 4;
  ctx.strokeRect(4, 4, canvas.width - 8, canvas.height - 8);
  ctx.fillStyle = fgHex;
  ctx.font = 'bold 34px "Microsoft JhengHei UI", "Segoe UI", sans-serif';
  ctx.textAlign = 'center';
  ctx.textBaseline = 'middle';
  ctx.fillText(text, canvas.width / 2, subText ? 36 : 48);
  if (subText) {
    ctx.font = 'bold 20px "Cascadia Mono", monospace';
    ctx.fillStyle = '#cbd5e1';
    ctx.fillText(subText, canvas.width / 2, 70);
  }
  const tex = new THREE.CanvasTexture(canvas);
  tex.colorSpace = THREE.SRGBColorSpace;
  return tex;
}

function makeBeltTexture() {
  const canvas = document.createElement('canvas');
  canvas.width = 256;
  canvas.height = 128;
  const ctx = canvas.getContext('2d');
  ctx.fillStyle = '#1e293b';
  ctx.fillRect(0, 0, 256, 128);
  ctx.strokeStyle = '#334155';
  ctx.lineWidth = 6;
  for (let x = -64; x < 320; x += 32) {
    ctx.beginPath();
    ctx.moveTo(x, 0);
    ctx.lineTo(x + 28, 64);
    ctx.lineTo(x, 128);
    ctx.stroke();
  }
  const tex = new THREE.CanvasTexture(canvas);
  tex.wrapS = THREE.RepeatWrapping;
  tex.wrapT = THREE.RepeatWrapping;
  tex.repeat.set(6, 1);
  tex.colorSpace = THREE.SRGBColorSpace;
  return tex;
}

function registerInteractive(object3d, pointIndex, plcAddr, label) {
  object3d.traverse((child) => {
    if (child.isMesh) {
      child.userData.yPoint = { pointIndex, plcAddr, label };
      interactiveMeshes.push(child);
    }
  });
}

function createLedMesh(radius = 0.08, offHex = 0x334155) {
  const mat = new THREE.MeshStandardMaterial({
    color: offHex,
    emissive: 0x000000,
    emissiveIntensity: 0.1,
    roughness: 0.3,
    metalness: 0.2
  });
  const mesh = new THREE.Mesh(new THREE.SphereGeometry(radius, 16, 12), mat);
  return mesh;
}

function setLedState(ledMesh, isOn, onColorHex, intensity = 2.0) {
  if (!ledMesh) return;
  const mat = ledMesh.material;
  if (isOn) {
    mat.color.setHex(onColorHex);
    mat.emissive.setHex(onColorHex);
    mat.emissiveIntensity = intensity;
  } else {
    mat.color.setHex(0x334155);
    mat.emissive.setHex(0x000000);
    mat.emissiveIntensity = 0.05;
  }
}

function buildWorktableBase(root) {
  const tableMat = new THREE.MeshStandardMaterial({
    color: 0x1e2633,
    metalness: 0.45,
    roughness: 0.55
  });
  const aluMat = new THREE.MeshStandardMaterial({
    color: 0x94a3b8,
    metalness: 0.78,
    roughness: 0.3
  });

  const base = new THREE.Mesh(new THREE.BoxGeometry(12.6, 0.36, 7.6), tableMat);
  base.position.set(0.0, 0.18, 0.0);
  base.receiveShadow = true;
  root.add(base);

  // 鋁擠型邊框
  const frameFront = new THREE.Mesh(new THREE.BoxGeometry(12.66, 0.14, 0.14), aluMat);
  frameFront.position.set(0.0, 0.36, 3.78);
  const frameBack = frameFront.clone();
  frameBack.position.z = -3.78;
  root.add(frameFront, frameBack);

  const grid = new THREE.GridHelper(22, 22, 0x334155, 0x162032);
  grid.position.y = 0.01;
  root.add(grid);
}

function buildConveyorAndTray(root) {
  const aluMat = new THREE.MeshStandardMaterial({ color: 0x64748b, metalness: 0.75, roughness: 0.32 });
  const darkMetal = new THREE.MeshStandardMaterial({ color: 0x334155, metalness: 0.65, roughness: 0.4 });
  const rollerMat = new THREE.MeshStandardMaterial({ color: 0xcbd5e1, metalness: 0.85, roughness: 0.25 });

  // 輸送軌道本體（涵蓋 p0..p2 全行程）
  const railGroup = new THREE.Group();
  railGroup.position.set(0.0, 0.36, POS.TRAY_Z);
  root.add(railGroup);

  const bed = new THREE.Mesh(new THREE.BoxGeometry(9.6, 0.22, 1.55), darkMetal);
  bed.position.y = 0.11;
  bed.castShadow = true;
  bed.receiveShadow = true;
  railGroup.add(bed);

  // 皮帶紋理面
  rig.beltTexture = makeBeltTexture();
  const beltMat = new THREE.MeshStandardMaterial({
    map: rig.beltTexture,
    roughness: 0.75,
    metalness: 0.15
  });
  const belt = new THREE.Mesh(new THREE.BoxGeometry(9.1, 0.04, 1.15), beltMat);
  belt.position.y = 0.23;
  belt.receiveShadow = true;
  railGroup.add(belt);

  // 滾輪（11 組）
  for (let i = 0; i < 11; i++) {
    const roller = new THREE.Mesh(new THREE.CylinderGeometry(0.11, 0.11, 1.24, 16), rollerMat);
    roller.rotation.x = Math.PI / 2;
    roller.position.set(-4.4 + i * 0.88, 0.19, 0);
    roller.castShadow = true;
    railGroup.add(roller);
    rig.rollers.push(roller);
  }

  // R1 / R2 馬達外殼（可點擊切換 Y5 / Y6）
  const motorR1 = new THREE.Mesh(
    new THREE.CylinderGeometry(0.24, 0.24, 0.55, 18),
    new THREE.MeshStandardMaterial({ color: 0x0284c7, metalness: 0.5, roughness: 0.4 })
  );
  motorR1.rotation.x = Math.PI / 2;
  motorR1.position.set(4.75, 0.26, 0.85);
  railGroup.add(motorR1);
  registerInteractive(motorR1, Y_INDEX.R1, 'Y5', 'R1 整列盤前進 M+');

  const motorR2 = new THREE.Mesh(
    new THREE.CylinderGeometry(0.22, 0.22, 0.5, 18),
    new THREE.MeshStandardMaterial({ color: 0x6366f1, metalness: 0.5, roughness: 0.4 })
  );
  motorR2.rotation.x = Math.PI / 2;
  motorR2.position.set(-4.75, 0.26, 0.85);
  railGroup.add(motorR2);
  registerInteractive(motorR2, Y_INDEX.R2, 'Y6', 'R2 整列盤後退 M-');

  // 格位光電極限感測器 p0(X5), p1(X6), p2(X7)
  const limitSpecs = [
    { key: 'p0', worldX: 0, label: 'p0(X5)' },
    { key: 'p1', worldX: POS.SLOT_STEP_X, label: 'p1(X6)' },
    { key: 'p2', worldX: POS.SLOT_STEP_X * 2, label: 'p2(X7)' }
  ];
  for (const spec of limitSpecs) {
    const bracket = new THREE.Mesh(new THREE.BoxGeometry(0.26, 0.22, 0.22), aluMat);
    bracket.position.set(spec.worldX, 0.5, POS.TRAY_Z + 0.92);
    root.add(bracket);
    const led = createLedMesh(0.075);
    led.position.set(spec.worldX, 0.65, POS.TRAY_Z + 0.92);
    root.add(led);
    rig.trayLimitLeds[spec.key] = led;
  }

  // 可移動載料整列盤 (含 Slot 0 / Slot 2 / Slot 3)
  rig.trayGroup = new THREE.Group();
  rig.trayGroup.position.set(0, 0.64, POS.TRAY_Z);
  root.add(rig.trayGroup);

  const trayBody = new THREE.Mesh(
    new THREE.BoxGeometry(5.2, 0.16, 1.32),
    new THREE.MeshStandardMaterial({ color: 0x475569, metalness: 0.6, roughness: 0.35 })
  );
  trayBody.position.set(-POS.SLOT_STEP_X, 0, 0);
  trayBody.castShadow = true;
  trayBody.receiveShadow = true;
  rig.trayGroup.add(trayBody);
  registerInteractive(trayBody, Y_INDEX.R1, 'Y5', 'R1 整列盤前進 M+');

  const slotDefs = [
    { slot: 0, localX: 0, title: 'SLOT 0', sub: 'p0 良品', bg: '#065f46' },
    { slot: 2, localX: -POS.SLOT_STEP_X, title: 'SLOT 2', sub: 'p1 分流', bg: '#92400e' },
    { slot: 3, localX: -POS.SLOT_STEP_X * 2, title: 'SLOT 3', sub: 'p2 分流', bg: '#7c2d12' }
  ];

  for (const def of slotDefs) {
    const pocket = new THREE.Mesh(
      new THREE.BoxGeometry(1.1, 0.06, 0.96),
      new THREE.MeshStandardMaterial({ color: 0x0f172a, roughness: 0.8 })
    );
    pocket.position.set(def.localX, 0.08, 0);
    rig.trayGroup.add(pocket);

    const sign = new THREE.Mesh(
      new THREE.PlaneGeometry(1.15, 0.42),
      new THREE.MeshBasicMaterial({ map: makeSignTexture(def.title, def.bg, '#ffffff', def.sub) })
    );
    sign.rotation.x = -Math.PI / 2;
    sign.position.set(def.localX, 0.1, 0.78);
    rig.trayGroup.add(sign);

    // 預建最多 4 個已完成計數小型指示方塊
    const tokens = [];
    for (let i = 0; i < 4; i++) {
      const token = new THREE.Mesh(
        new THREE.CylinderGeometry(0.11, 0.11, 0.08, 12),
        new THREE.MeshStandardMaterial({
          color: def.slot === 0 ? 0x34d399 : 0xfbbf24,
          metalness: 0.5,
          roughness: 0.3
        })
      );
      token.position.set(def.localX - 0.35 + i * 0.23, 0.15, -0.35);
      token.visible = false;
      rig.trayGroup.add(token);
      tokens.push(token);
    }
    rig.slotTokens[def.slot] = tokens;
  }
}

function buildDivertPusherAndZone(root) {
  // 分流區地板標識 (slot2 / slot3)
  const divertApron = new THREE.Mesh(
    new THREE.BoxGeometry(4.6, 0.04, 1.35),
    new THREE.MeshStandardMaterial({ color: 0x1e1b18, roughness: 0.75 })
  );
  divertApron.position.set(0.0, 0.38, POS.TRAY_Z - 1.38);
  root.add(divertApron);

  const slot2ZoneSign = new THREE.Mesh(
    new THREE.PlaneGeometry(1.4, 0.52),
    new THREE.MeshBasicMaterial({ map: makeSignTexture('slot2 分流區', '#1e293b', '#fbbf24', 'p1 / Y7') })
  );
  slot2ZoneSign.rotation.x = -Math.PI / 2;
  slot2ZoneSign.position.set(-1.35, 0.41, POS.TRAY_Z - 1.35);
  root.add(slot2ZoneSign);

  const slot3ZoneSign = new THREE.Mesh(
    new THREE.PlaneGeometry(1.4, 0.52),
    new THREE.MeshBasicMaterial({ map: makeSignTexture('slot3 分流區', '#1e293b', '#f97316', 'p2 / Y7') })
  );
  slot3ZoneSign.rotation.x = -Math.PI / 2;
  slot3ZoneSign.position.set(1.35, 0.41, POS.TRAY_Z - 1.35);
  root.add(slot3ZoneSign);

  // 黑色分流推桿氣壓缸 (依 Y7 伸出/縮回)
  const blackBodyMat = new THREE.MeshStandardMaterial({
    color: 0x111827,
    metalness: 0.65,
    roughness: 0.35
  });
  const blackCapMat = new THREE.MeshStandardMaterial({
    color: 0x1f2937,
    metalness: 0.5,
    roughness: 0.5
  });
  const rodMat = new THREE.MeshStandardMaterial({
    color: 0xe2e8f0,
    metalness: 0.9,
    roughness: 0.18
  });

  const pusherHousing = new THREE.Group();
  pusherHousing.position.set(0, 0.85, -3.45);
  root.add(pusherHousing);

  const mountStand = new THREE.Mesh(new THREE.BoxGeometry(0.54, 0.5, 0.82), blackCapMat);
  mountStand.position.y = -0.24;
  pusherHousing.add(mountStand);

  const cylBarrel = new THREE.Mesh(new THREE.BoxGeometry(0.42, 0.42, 0.9), blackBodyMat);
  cylBarrel.castShadow = true;
  pusherHousing.add(cylBarrel);
  registerInteractive(pusherHousing, Y_INDEX.DIVERT_PUSH, 'Y7', '黑色分流推桿 (Y7)');

  const rodGroup = new THREE.Group();
  rodGroup.position.set(0, 0.85, POS.PUSHER_RETRACT_Z);
  root.add(rodGroup);

  const pistonRod = new THREE.Mesh(new THREE.CylinderGeometry(0.08, 0.08, 1.05, 16), rodMat);
  pistonRod.rotation.x = Math.PI / 2;
  pistonRod.position.z = -0.25;
  rodGroup.add(pistonRod);

  const pusherHead = new THREE.Mesh(new THREE.BoxGeometry(0.65, 0.34, 0.16), blackBodyMat);
  pusherHead.position.z = 0.28;
  pusherHead.castShadow = true;
  rodGroup.add(pusherHead);
  registerInteractive(rodGroup, Y_INDEX.DIVERT_PUSH, 'Y7', '黑色分流推桿 (Y7)');

  rig.divertPusherRod = rodGroup;
}

function buildFeedStationAndCylA(root) {
  const aluMat = new THREE.MeshStandardMaterial({ color: 0x94a3b8, metalness: 0.75, roughness: 0.3 });
  const darkMat = new THREE.MeshStandardMaterial({ color: 0x1e293b, metalness: 0.5, roughness: 0.5 });

  // 進料 / 秤重平台
  const nest = new THREE.Mesh(new THREE.BoxGeometry(1.4, 0.42, 1.3), darkMat);
  nest.position.set(0, 0.57, POS.FEED_Z);
  nest.castShadow = true;
  nest.receiveShadow = true;
  root.add(nest);

  const nestSign = new THREE.Mesh(
    new THREE.PlaneGeometry(1.3, 0.38),
    new THREE.MeshBasicMaterial({ map: makeSignTexture('感測進料站', '#0f172a', '#38bdf8', 's0 / s1 / s2') })
  );
  nestSign.rotation.x = -Math.PI / 2;
  nestSign.position.set(0, 0.39, POS.FEED_Z + 0.96);
  root.add(nestSign);

  // 感測支架與光束 (s0=x[8], s1=x[9], s2=x[10])
  const sensorDefs = [
    { key: 's0', x: 0, y: 0.92, zOffset: 0.32, color: 0x38bdf8 },
    { key: 's1', x: 0, y: 1.12, zOffset: 0.0, color: 0x22c55e },
    { key: 's2', x: 0, y: 0.92, zOffset: -0.32, color: 0xf59e0b }
  ];

  for (const s of sensorDefs) {
    const emitter = new THREE.Mesh(new THREE.BoxGeometry(0.14, 0.14, 0.14), darkMat);
    emitter.position.set(-0.76, s.y, POS.FEED_Z + s.zOffset);
    const receiver = emitter.clone();
    receiver.position.x = 0.76;
    root.add(emitter, receiver);

    const beamMat = new THREE.MeshBasicMaterial({
      color: s.color,
      transparent: true,
      opacity: 0.85
    });
    const beam = new THREE.Mesh(new THREE.CylinderGeometry(0.025, 0.025, 1.44, 10), beamMat);
    beam.rotation.z = Math.PI / 2;
    beam.position.set(0, s.y, POS.FEED_Z + s.zOffset);
    beam.visible = false;
    root.add(beam);
    rig.sensorBeams[s.key] = beam;
  }

  // 頂料缸 A 門型支撐架 (設於側向避免與 X-Z 臂衝突)
  const postL = new THREE.Mesh(new THREE.BoxGeometry(0.14, 2.5, 0.16), aluMat);
  postL.position.set(-1.05, 1.61, POS.FEED_Z);
  const postR = postL.clone();
  postR.position.x = 1.05;
  const crossBeam = new THREE.Mesh(new THREE.BoxGeometry(2.25, 0.16, 0.22), aluMat);
  crossBeam.position.set(0, 2.84, POS.FEED_Z);
  root.add(postL, postR, crossBeam);

  // 頂料缸 A 缸體（點選切換 Y0）
  const cylABody = new THREE.Mesh(
    new THREE.CylinderGeometry(0.22, 0.22, 0.72, 18),
    new THREE.MeshStandardMaterial({ color: 0x0ea5e9, metalness: 0.55, roughness: 0.35 })
  );
  cylABody.position.set(0, 2.52, POS.FEED_Z);
  cylABody.castShadow = true;
  root.add(cylABody);
  registerInteractive(cylABody, Y_INDEX.A, 'Y0', 'A 頂料缸下降 (Y0)');

  rig.cylALed = createLedMesh(0.08);
  rig.cylALed.position.set(0.32, 2.75, POS.FEED_Z);
  root.add(rig.cylALed);

  // 頂料缸 A 活塞桿
  const rodGroup = new THREE.Group();
  rodGroup.position.set(0, POS.CYL_A_UP_Y, POS.FEED_Z);
  root.add(rodGroup);

  const rod = new THREE.Mesh(
    new THREE.CylinderGeometry(0.07, 0.07, 0.88, 16),
    new THREE.MeshStandardMaterial({ color: 0xe2e8f0, metalness: 0.9, roughness: 0.15 })
  );
  rod.position.y = 0.05;
  const pad = new THREE.Mesh(
    new THREE.CylinderGeometry(0.24, 0.24, 0.09, 18),
    new THREE.MeshStandardMaterial({ color: 0xf59e0b, metalness: 0.4, roughness: 0.5 })
  );
  pad.position.y = -0.38;
  rodGroup.add(rod, pad);
  registerInteractive(rodGroup, Y_INDEX.A, 'Y0', 'A 頂料缸下降 (Y0)');

  rig.cylARod = rodGroup;
}

function buildGantryRobot(root) {
  const frameMat = new THREE.MeshStandardMaterial({ color: 0x64748b, metalness: 0.8, roughness: 0.28 });
  const slideMat = new THREE.MeshStandardMaterial({ color: 0x0284c7, metalness: 0.55, roughness: 0.35 });
  const vertMat = new THREE.MeshStandardMaterial({ color: 0x3b82f6, metalness: 0.55, roughness: 0.35 });
  const flipMat = new THREE.MeshStandardMaterial({ color: 0xf59e0b, metalness: 0.65, roughness: 0.3 });
  const jawMat = new THREE.MeshStandardMaterial({ color: 0xe2e8f0, metalness: 0.85, roughness: 0.22 });

  // Z 向門型軌道 (x = +1.35 與 -1.35 支撐橫梁)
  const gantryHeight = 3.55;
  const pillarPositions = [
    [-1.45, -2.5],
    [1.45, -2.5],
    [-1.45, 2.95],
    [1.45, 2.95]
  ];
  for (const [px, pz] of pillarPositions) {
    const pillar = new THREE.Mesh(new THREE.BoxGeometry(0.16, gantryHeight, 0.16), frameMat);
    pillar.position.set(px, 0.36 + gantryHeight / 2, pz);
    pillar.castShadow = true;
    root.add(pillar);
  }

  const railL = new THREE.Mesh(new THREE.BoxGeometry(0.14, 0.18, 5.65), frameMat);
  railL.position.set(-1.45, 0.36 + gantryHeight, 0.22);
  const railR = railL.clone();
  railR.position.x = 1.45;
  root.add(railL, railR);

  // b0(X2) / b1(X1) 滑座極限 LED
  rig.slideLimitLeds.b0 = createLedMesh(0.085);
  rig.slideLimitLeds.b0.position.set(1.55, 0.36 + gantryHeight + 0.14, POS.SLIDE_B0_Z);
  rig.slideLimitLeds.b1 = createLedMesh(0.085);
  rig.slideLimitLeds.b1.position.set(1.55, 0.36 + gantryHeight + 0.14, POS.SLIDE_B1_Z);
  root.add(rig.slideLimitLeds.b0, rig.slideLimitLeds.b1);

  // 水平滑座 B (沿 Z 軸移動)
  rig.slideBGroup = new THREE.Group();
  rig.slideBGroup.position.set(0, 0.36 + gantryHeight, POS.SLIDE_B0_Z);
  root.add(rig.slideBGroup);

  const crossCarriage = new THREE.Mesh(new THREE.BoxGeometry(3.05, 0.24, 0.56), slideMat);
  crossCarriage.castShadow = true;
  rig.slideBGroup.add(crossCarriage);
  registerInteractive(crossCarriage, Y_INDEX.B_PLUS, 'Y1', 'B+ 水平缸前進 (Y1)');

  const retractTab = new THREE.Mesh(
    new THREE.BoxGeometry(0.46, 0.26, 0.22),
    new THREE.MeshStandardMaterial({ color: 0x6366f1, metalness: 0.5, roughness: 0.4 })
  );
  retractTab.position.set(-1.15, 0.2, -0.15);
  rig.slideBGroup.add(retractTab);
  registerInteractive(retractTab, Y_INDEX.B_MINUS, 'Y2', 'B- 水平缸後退 (Y2)');

  // 垂直升降柱 C (相對於 slideBGroup 垂直移動)
  rig.colCGroup = new THREE.Group();
  rig.colCGroup.position.set(0, -1.16, 0); // local Y relative to slideB (3.91 - 1.16 = 2.75)
  rig.slideBGroup.add(rig.colCGroup);

  const vertGuide = new THREE.Mesh(new THREE.BoxGeometry(0.32, 1.45, 0.32), vertMat);
  vertGuide.position.y = 0.65;
  vertGuide.castShadow = true;
  rig.colCGroup.add(vertGuide);
  registerInteractive(vertGuide, Y_INDEX.C, 'Y3', 'C 垂直缸下降 (Y3)');

  // c0 / c1 LED
  rig.slideLimitLeds.c0 = createLedMesh(0.065);
  rig.slideLimitLeds.c0.position.set(0.24, 1.15, 0);
  rig.slideLimitLeds.c1 = createLedMesh(0.065);
  rig.slideLimitLeds.c1.position.set(0.24, 0.25, 0);
  rig.colCGroup.add(rig.slideLimitLeds.c0, rig.slideLimitLeds.c1);

  // 姿勢翻轉氣壓缸 (依 Y4 作動翻轉)
  rig.postureFlipGroup = new THREE.Group();
  rig.postureFlipGroup.position.set(0, -0.12, 0);
  rig.colCGroup.add(rig.postureFlipGroup);

  const flipRotaryHub = new THREE.Mesh(new THREE.CylinderGeometry(0.22, 0.22, 0.28, 20), flipMat);
  flipRotaryHub.rotation.z = Math.PI / 2;
  flipRotaryHub.castShadow = true;
  rig.postureFlipGroup.add(flipRotaryHub);

  // 不對稱翻轉標記翼片，方便觀察 Y4 180 度翻轉姿態
  const flipVane = new THREE.Mesh(
    new THREE.BoxGeometry(0.1, 0.14, 0.44),
    new THREE.MeshStandardMaterial({ color: 0xef4444, metalness: 0.4, roughness: 0.4 })
  );
  flipVane.position.set(0.18, 0.08, 0.14);
  rig.postureFlipGroup.add(flipVane);
  registerInteractive(rig.postureFlipGroup, Y_INDEX.FLIP, 'Y4', '姿勢翻轉氣壓缸 (Y4)');

  // 夾爪 D 本體與左右爪指
  const gripperBase = new THREE.Mesh(
    new THREE.BoxGeometry(0.84, 0.14, 0.28),
    new THREE.MeshStandardMaterial({ color: 0x334155, metalness: 0.7, roughness: 0.35 })
  );
  gripperBase.position.y = -0.22;
  rig.postureFlipGroup.add(gripperBase);
  registerInteractive(gripperBase, Y_INDEX.D_PLUS, 'Y10', 'D+ 夾爪閉合 (Y10)');

  rig.gripperCoilLeds.dPlus = createLedMesh(0.055);
  rig.gripperCoilLeds.dPlus.position.set(-0.34, -0.22, 0.18);
  rig.gripperCoilLeds.dMinus = createLedMesh(0.055);
  rig.gripperCoilLeds.dMinus.position.set(0.34, -0.22, 0.18);
  rig.postureFlipGroup.add(rig.gripperCoilLeds.dPlus, rig.gripperCoilLeds.dMinus);

  rig.jawLeft = new THREE.Mesh(new THREE.BoxGeometry(0.1, 0.46, 0.22), jawMat);
  rig.jawLeft.position.set(-0.34, -0.5, 0);
  rig.jawLeft.castShadow = true;
  rig.jawRight = new THREE.Mesh(new THREE.BoxGeometry(0.1, 0.46, 0.22), jawMat);
  rig.jawRight.position.set(0.34, -0.5, 0);
  rig.jawRight.castShadow = true;
  rig.postureFlipGroup.add(rig.jawLeft, rig.jawRight);
  registerInteractive(rig.jawLeft, Y_INDEX.D_PLUS, 'Y10', 'D+ 夾爪閉合 (Y10)');
  registerInteractive(rig.jawRight, Y_INDEX.D_MINUS, 'Y11', 'D- 夾爪打開 (Y11)');
}

function buildSignalTower(root) {
  const towerBase = new THREE.Group();
  towerBase.position.set(5.35, 0.36, -2.55);
  root.add(towerBase);

  const pole = new THREE.Mesh(
    new THREE.CylinderGeometry(0.08, 0.1, 1.9, 16),
    new THREE.MeshStandardMaterial({ color: 0x94a3b8, metalness: 0.85, roughness: 0.25 })
  );
  pole.position.y = 0.95;
  towerBase.add(pole);

  const specs = [
    { key: 'GL', y: 2.02, color: 0x22c55e, pointIndex: Y_INDEX.GL, addr: 'Y17', label: 'GL 綠燈 (Y17)' },
    { key: 'YL', y: 2.42, color: 0xf59e0b, pointIndex: Y_INDEX.YL, addr: 'Y16', label: 'YL 黃燈 (Y16)' },
    { key: 'RL', y: 2.82, color: 0xef4444, pointIndex: Y_INDEX.RL, addr: 'Y15', label: 'RL 紅燈 (Y15)' }
  ];

  for (const s of specs) {
    const mat = new THREE.MeshStandardMaterial({
      color: 0x1e293b,
      emissive: s.color,
      emissiveIntensity: 0.08,
      roughness: 0.25,
      metalness: 0.1
    });
    const lens = new THREE.Mesh(new THREE.CylinderGeometry(0.22, 0.22, 0.36, 20), mat);
    lens.position.y = s.y;
    lens.castShadow = true;
    towerBase.add(lens);
    registerInteractive(lens, s.pointIndex, s.addr, s.label);
    rig.towerLamps[s.key] = { mesh: lens, color: s.color };
  }

  const cap = new THREE.Mesh(
    new THREE.CylinderGeometry(0.23, 0.23, 0.08, 20),
    new THREE.MeshStandardMaterial({ color: 0x0f172a, roughness: 0.5 })
  );
  cap.position.y = 3.04;
  towerBase.add(cap);
}

function buildWorkpieceModel(root) {
  rig.workpieceGroup = new THREE.Group();
  rig.workpieceGroup.visible = false;
  root.add(rig.workpieceGroup);

  rig.workpieceMatSilver = new THREE.MeshStandardMaterial({
    color: 0xd1d5db,
    metalness: 0.85,
    roughness: 0.22
  });
  rig.workpieceMatPlastic = new THREE.MeshStandardMaterial({
    color: 0xf1f5f9,
    metalness: 0.12,
    roughness: 0.52
  });
  rig.workpieceMatStripe = new THREE.MeshStandardMaterial({
    color: 0xdc2626,
    metalness: 0.25,
    roughness: 0.4
  });

  rig.workpieceRoundMesh = new THREE.Mesh(
    new THREE.CylinderGeometry(0.32, 0.32, 0.44, 24),
    rig.workpieceMatSilver
  );
  rig.workpieceRoundMesh.castShadow = true;

  rig.workpieceBoxMesh = new THREE.Mesh(
    new THREE.BoxGeometry(0.58, 0.44, 0.58),
    rig.workpieceMatPlastic
  );
  rig.workpieceBoxMesh.castShadow = true;

  // 紅/黑識別色環帶
  rig.workpieceStripeMesh = new THREE.Mesh(
    new THREE.BoxGeometry(0.61, 0.11, 0.61),
    rig.workpieceMatStripe
  );
  rig.workpieceStripeMesh.position.y = 0.08;

  rig.workpieceGroup.add(rig.workpieceRoundMesh, rig.workpieceBoxMesh, rig.workpieceStripeMesh);
}

function initThreeScene() {
  scene = new THREE.Scene();
  scene.background = new THREE.Color(0x0a1019);
  scene.fog = new THREE.Fog(0x0a1019, 16, 36);

  const width = dom.viewport.clientWidth || window.innerWidth;
  const height = dom.viewport.clientHeight || window.innerHeight;

  camera = new THREE.PerspectiveCamera(44, width / height, 0.1, 100);
  camera.position.set(6.8, 6.2, 8.2);

  renderer = new THREE.WebGLRenderer({ antialias: true, powerPreference: 'high-performance' });
  renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
  renderer.setSize(width, height);
  renderer.shadowMap.enabled = true;
  renderer.shadowMap.type = THREE.PCFSoftShadowMap;
  dom.viewport.appendChild(renderer.domElement);

  controls = new OrbitControls(camera, renderer.domElement);
  controls.enableDamping = true;
  controls.dampingFactor = 0.08;
  controls.target.set(-0.4, 1.4, 0.1);
  controls.minDistance = 4.2;
  controls.maxDistance = 20;
  controls.maxPolarAngle = Math.PI * 0.48;
  controls.update();

  // 光源
  const hemi = new THREE.HemisphereLight(0xdbeafe, 0x1e293b, 1.05);
  scene.add(hemi);

  const keyLight = new THREE.DirectionalLight(0xffffff, 1.45);
  keyLight.position.set(7, 11, 7);
  keyLight.castShadow = true;
  keyLight.shadow.mapSize.set(1024, 1024);
  keyLight.shadow.camera.near = 1;
  keyLight.shadow.camera.far = 28;
  keyLight.shadow.camera.left = -7;
  keyLight.shadow.camera.right = 7;
  keyLight.shadow.camera.top = 7;
  keyLight.shadow.camera.bottom = -7;
  scene.add(keyLight);

  const fillLight = new THREE.DirectionalLight(0x93c5fd, 0.55);
  fillLight.position.set(-7, 5, -5);
  scene.add(fillLight);

  const machineRoot = new THREE.Group();
  scene.add(machineRoot);

  buildWorktableBase(machineRoot);
  buildConveyorAndTray(machineRoot);
  buildDivertPusherAndZone(machineRoot);
  buildFeedStationAndCylA(machineRoot);
  buildGantryRobot(machineRoot);
  buildSignalTower(machineRoot);
  buildWorkpieceModel(machineRoot);

  window.addEventListener('resize', handleResize);
  renderer.domElement.addEventListener('pointermove', handlePointerMove);
  renderer.domElement.addEventListener('pointerdown', handlePointerDown);
  renderer.domElement.addEventListener('pointerup', handlePointerUp);

  dom.btnResetCam.addEventListener('click', () => {
    camera.position.set(6.8, 6.2, 8.2);
    controls.target.set(-0.4, 1.4, 0.1);
    controls.update();
  });

  runtimeState.sceneReady = true;
}

function handleResize() {
  if (!renderer || !camera) return;
  const width = dom.viewport.clientWidth || window.innerWidth;
  const height = dom.viewport.clientHeight || window.innerHeight;
  camera.aspect = width / height;
  camera.updateProjectionMatrix();
  renderer.setSize(width, height);
}

function updatePointerRay(event) {
  if (!renderer || !camera) return null;
  const rect = renderer.domElement.getBoundingClientRect();
  pointerNdc.x = ((event.clientX - rect.left) / rect.width) * 2 - 1;
  pointerNdc.y = -((event.clientY - rect.top) / rect.height) * 2 + 1;
  raycaster.setFromCamera(pointerNdc, camera);
  const hits = raycaster.intersectObjects(interactiveMeshes, false);
  return hits.length > 0 ? hits[0].object.userData.yPoint : null;
}

function handlePointerMove(event) {
  const hit = updatePointerRay(event);
  hoveredTarget = hit;
  if (hit) {
    renderer.domElement.style.cursor = 'pointer';
    dom.hoverHint.textContent = `點擊可切換 ${hit.plcAddr}：${hit.label}`;
  } else {
    renderer.domElement.style.cursor = 'grab';
    dom.hoverHint.textContent = '滑鼠懸停於 3D 機構可預覽對應輸出點位';
  }
}

function handlePointerDown(event) {
  pointerDownPos = { x: event.clientX, y: event.clientY };
}

function handlePointerUp(event) {
  if (!pointerDownPos) return;
  const dx = event.clientX - pointerDownPos.x;
  const dy = event.clientY - pointerDownPos.y;
  pointerDownPos = null;

  if (Math.hypot(dx, dy) > 6) {
    return; // 視角拖曳，不誤觸 3D 點擊
  }

  const hit = updatePointerRay(event) || hoveredTarget;
  if (hit) {
    const currentY = Boolean(runtimeState.lastState?.y?.[hit.pointIndex]);
    sendForceY(hit.pointIndex, !currentY, `${hit.plcAddr} (${hit.label})`);
  }
}

// ============================================================================
// WebSocket plcState -> 目標位置映射與 HUD 同步
// ============================================================================
function computeTargetsFromState(state) {
  const x = state.x || [];
  const y = state.y || [];

  // 1. 整列盤位置（嚴格由 p0/p1/p2 與 R1/R2 決定）
  if (x[X_INDEX.p2]) {
    poseTargets.trayX = POS.SLOT_STEP_X * 2;
  } else if (x[X_INDEX.p1]) {
    poseTargets.trayX = POS.SLOT_STEP_X;
  } else if (x[X_INDEX.p0]) {
    poseTargets.trayX = 0;
  } else if (y[Y_INDEX.R1] && !y[Y_INDEX.R2]) {
    poseTargets.trayX = Math.min(POS.SLOT_STEP_X * 2, poseTargets.trayX + POS.SLOT_STEP_X * 0.5);
  } else if (y[Y_INDEX.R2] && !y[Y_INDEX.R1]) {
    poseTargets.trayX = Math.max(0, poseTargets.trayX - POS.SLOT_STEP_X * 0.5);
  }

  // 2. 頂料缸 A (y[0] 下降 / x[0] a0 上端點)
  const aDown = !x[X_INDEX.a0] || Boolean(y[Y_INDEX.A] && !state.isEmergencyActive);
  poseTargets.cylAY = aDown ? POS.CYL_A_DOWN_Y : POS.CYL_A_UP_Y;

  // 3. 水平滑座 B (x[1] b1, x[2] b0, y[1] B+, y[2] B-)
  if (x[X_INDEX.b1] && !x[X_INDEX.b0]) {
    poseTargets.slideBZ = POS.SLIDE_B1_Z;
  } else if (x[X_INDEX.b0] && !x[X_INDEX.b1]) {
    poseTargets.slideBZ = POS.SLIDE_B0_Z;
  } else if (y[Y_INDEX.B_PLUS] && !y[Y_INDEX.B_MINUS]) {
    poseTargets.slideBZ = POS.SLIDE_B1_Z;
  } else if (y[Y_INDEX.B_MINUS] && !y[Y_INDEX.B_PLUS]) {
    poseTargets.slideBZ = POS.SLIDE_B0_Z;
  }

  // 4. 垂直升降柱 C (x[3] c1, x[4] c0, y[3] C)
  const cDown = Boolean(x[X_INDEX.c1]) || (!x[X_INDEX.c0] && Boolean(y[Y_INDEX.C]));
  poseTargets.colCY = cDown ? POS.COL_DOWN_Y : POS.COL_UP_Y;

  // 5. 姿勢翻轉氣壓缸 (y[4])
  poseTargets.flipAngle = y[Y_INDEX.FLIP] ? Math.PI : 0;

  // 6. 夾爪 D (isGripperClosed, y[8], y[9])
  const closed = Boolean(state.isGripperClosed) || (Boolean(y[Y_INDEX.D_PLUS]) && !y[Y_INDEX.D_MINUS]);
  poseTargets.jawOffset = closed ? 0.21 : 0.36;

  // 7. 黑色分流推桿 (y[7])
  poseTargets.pusherZ = y[Y_INDEX.DIVERT_PUSH] ? POS.PUSHER_EXTEND_Z : POS.PUSHER_RETRACT_Z;
}

function updateSignalAndSensorLights(state) {
  const x = state.x || [];
  const y = state.y || [];

  // 感測光束 s0(x[8]), s1(x[9]), s2(x[10])
  if (rig.sensorBeams.s0) rig.sensorBeams.s0.visible = Boolean(x[X_INDEX.s0]);
  if (rig.sensorBeams.s1) rig.sensorBeams.s1.visible = Boolean(x[X_INDEX.s1]);
  if (rig.sensorBeams.s2) rig.sensorBeams.s2.visible = Boolean(x[X_INDEX.s2]);

  // 極限感測 LED
  setLedState(rig.cylALed, Boolean(x[X_INDEX.a0]), 0x22c55e);
  setLedState(rig.trayLimitLeds.p0, Boolean(x[X_INDEX.p0]), 0x22c55e);
  setLedState(rig.trayLimitLeds.p1, Boolean(x[X_INDEX.p1]), 0x38bdf8);
  setLedState(rig.trayLimitLeds.p2, Boolean(x[X_INDEX.p2]), 0xf59e0b);
  setLedState(rig.slideLimitLeds.b0, Boolean(x[X_INDEX.b0]), 0x22c55e);
  setLedState(rig.slideLimitLeds.b1, Boolean(x[X_INDEX.b1]), 0x38bdf8);
  setLedState(rig.slideLimitLeds.c0, Boolean(x[X_INDEX.c0]), 0x22c55e);
  setLedState(rig.slideLimitLeds.c1, Boolean(x[X_INDEX.c1]), 0xf59e0b);

  // 夾爪線圈指示 LED
  setLedState(rig.gripperCoilLeds.dPlus, Boolean(y[Y_INDEX.D_PLUS]), 0xf59e0b);
  setLedState(rig.gripperCoilLeds.dMinus, Boolean(y[Y_INDEX.D_MINUS]), 0x38bdf8);

  // 三色警示燈塔 RL(y[13]), YL(y[14]), GL(y[15])
  const lampSpecs = [
    { key: 'RL', on: Boolean(y[Y_INDEX.RL]) },
    { key: 'YL', on: Boolean(y[Y_INDEX.YL]) },
    { key: 'GL', on: Boolean(y[Y_INDEX.GL]) }
  ];
  for (const item of lampSpecs) {
    const lamp = rig.towerLamps[item.key];
    if (!lamp) continue;
    const mat = lamp.mesh.material;
    if (item.on) {
      mat.color.setHex(lamp.color);
      mat.emissiveIntensity = 2.2;
    } else {
      mat.color.setHex(0x1e293b);
      mat.emissiveIntensity = 0.06;
    }
  }
}

function updateWorkpieceVisual(state) {
  if (!rig.workpieceGroup) return;
  const wp = state.workpiece || {};
  const x = state.x || [];
  const counts = state.counts || {};

  // 更新格位累積指示顆粒
  const slotCounts = {
    0: counts.slot0 || 0,
    2: counts.slot2 || 0,
    3: counts.slot3 || 0
  };
  for (const slotKey of [0, 2, 3]) {
    const tokens = rig.slotTokens[slotKey] || [];
    const n = Math.min(tokens.length, slotCounts[slotKey]);
    for (let i = 0; i < tokens.length; i++) {
      tokens[i].visible = i < n;
    }
  }

  const hasVisibleWorkpiece = Boolean(wp.hasWorkpiece) || Boolean(x[X_INDEX.s0]);
  if (!hasVisibleWorkpiece) {
    rig.workpieceGroup.visible = false;
    return;
  }

  rig.workpieceGroup.visible = true;
  const isRound = wp.workpieceType === 'RoundAluminum';
  const isSquarePlastic = wp.workpieceType === 'SquarePlastic';

  rig.workpieceRoundMesh.visible = isRound;
  rig.workpieceBoxMesh.visible = !isRound;
  rig.workpieceStripeMesh.visible = false;

  if (isRound) {
    // 紅色工件：圓形 柱狀; 輕
    rig.workpieceMatSilver.color.setHex(0xdc2626);
    rig.workpieceMatSilver.metalness = 0.25;
    rig.workpieceMatSilver.roughness = 0.45;
  } else if (isSquarePlastic) {
    // 藍色工件：方形; 次重
    rig.workpieceMatPlastic.color.setHex(0x2563eb);
    rig.workpieceMatPlastic.metalness = 0.15;
    rig.workpieceMatPlastic.roughness = 0.45;
  } else {
    // 銀色工件：方形; 重
    rig.workpieceMatPlastic.color.setHex(0xd1d5db);
    rig.workpieceMatPlastic.metalness = 0.85;
    rig.workpieceMatPlastic.roughness = 0.22;
  }

  // 依據 phase 與 isGripperClosed 決定工件跟隨位置
  const placedPhases = new Set([
    'Step11_GripperOpen',
    'Step13_VertUpPlace',
    'Step14_TrayRetract',
    'Step15_CompleteAndCount'
  ]);

  if (state.isGripperClosed) {
    // 跟隨夾爪中心
    const worldPos = new THREE.Vector3(0, -0.5, 0);
    rig.postureFlipGroup.updateMatrixWorld(true);
    worldPos.applyMatrix4(rig.postureFlipGroup.matrixWorld);
    rig.workpieceGroup.position.copy(worldPos);
    rig.workpieceGroup.rotation.z = rig.postureFlipGroup.rotation.z;
  } else if (placedPhases.has(state.phase)) {
    // 放置於整列盤目標格位
    const slotOffset =
      wp.targetSlot === 3 ? -POS.SLOT_STEP_X * 2 : wp.targetSlot === 2 ? -POS.SLOT_STEP_X : 0;
    rig.workpieceGroup.position.set(rig.trayGroup.position.x + slotOffset, 0.97, POS.TRAY_Z);
    rig.workpieceGroup.rotation.z = 0;
  } else {
    // 位於進料/重量感測平台
    rig.workpieceGroup.position.set(0, 1.0, POS.FEED_Z);
    rig.workpieceGroup.rotation.z = 0;
  }
}

function appendEpsonLog(text) {
  const container = document.getElementById('epson-packet-log');
  if (!container) return;
  const line = document.createElement('div');
  line.className = 'pkt-rx';
  const now = new Date();
  const ts = now.toTimeString().slice(0, 8);
  line.textContent = `[${ts}] ${text}`;
  container.prepend(line);
  while (container.childElementCount > 30) {
    container.removeChild(container.lastElementChild);
  }
}

function updateEpsonUi(state) {
  const dot = document.getElementById('epson-dot');
  const text = document.getElementById('epson-status-text');
  const connected = Boolean(state && state.epsonConnected);
  const port = (state && state.epsonServerPort) || 18400;
  const endpoint = (state && state.epsonEndpoint) || '';

  if (dot) {
    dot.className = `status-dot ${connected ? 'dot-online' : 'dot-offline'}`;
  }
  if (text) {
    text.textContent = connected
      ? `已連線 (${endpoint || '127.0.0.1'})`
      : `等待 Epson 連線 (Port ${port})...`;
  }

  for (const id of ['btn-epson-feed-all', 'btn-epson-feed-red', 'btn-epson-feed-silver', 'btn-epson-feed-blue']) {
    const btn = document.getElementById(id);
    if (btn) btn.disabled = !connected;
  }
}

function updateHudFromState(state) {
  updateEpsonUi(state);
  const x = state.x || [];
  const y = state.y || [];
  const wp = state.workpiece || {};
  const counts = state.counts || {};

  // 模式與連線來源標籤
  dom.modeBadge.textContent = MODE_LABELS[state.activeMode] || state.activeMode || '--';
  if (!state.connected) {
    dom.sourceBadge.textContent = 'PLC 未連線';
    dom.sourceBadge.className = 'badge badge-sim';
  } else if (state.isSimulation) {
    dom.sourceBadge.textContent = '模擬 PLC';
    dom.sourceBadge.className = 'badge badge-sim';
  } else {
    dom.sourceBadge.textContent = '實體 FX3U';
    dom.sourceBadge.className = 'badge badge-plc';
  }

  dom.pollLatency.textContent =
    typeof state.pollLatencyMs === 'number' ? `${state.pollLatencyMs.toFixed(1)} ms` : '-- ms';
  dom.stepText.textContent = state.stepText || '--';
  dom.phaseCode.textContent = `${state.phase || '--'} (#${state.phaseCode ?? '--'})`;

  // 急停橫幅
  if (state.isEmergencyActive) {
    dom.emsBanner.classList.remove('hidden');
    const sources = [];
    if (state.physicalEmsTripped) sources.push('實體 EMS (X17 NC=OFF)');
    if (state.softwareEmsLatched) sources.push('軟體急停鎖定');
    dom.emsReason.textContent = `${sources.join(' + ')} — 馬達與下降閥已切斷${
      state.isGripperClosed ? '，夾爪保持夾持不掉落' : ''
    }`;
  } else {
    dom.emsBanner.classList.add('hidden');
  }

  // 工件與姿勢
  dom.wpMaterial.textContent = wp.materialName || '無工件';
  dom.wpColor.textContent = `顏色：${wp.colorName || '無'}`;
  dom.wpPosture.textContent = wp.postureText || '--';
  dom.wpSlot.textContent = wp.hasWorkpiece ? SLOT_LABELS[wp.targetSlot] || `格位 ${wp.targetSlot}` : '--';
  dom.gripperState.textContent = state.isGripperClosed ? '夾持閉合' : '打開';

  dom.wpSwatch.className = 'wp-swatch ' + (
    wp.workpieceType === 'RoundAluminum'
      ? 'wp-round-alu'
      : wp.workpieceType === 'SquarePlastic'
        ? 'wp-square-plastic'
        : wp.workpieceType === 'SquareAluminum'
          ? 'wp-square-alu'
          : 'wp-none'
  );

  // 計數
  dom.cntGood.textContent = String(counts.good ?? 0);
  dom.cntDivert.textContent = String(counts.divert ?? 0);
  dom.cntSlot0.textContent = String(counts.slot0 ?? 0);
  dom.cntSlot2.textContent = String(counts.slot2 ?? 0);
  dom.cntSlot3.textContent = String(counts.slot3 ?? 0);
  dom.cntTotal.textContent = String(counts.total ?? 0);

  // X 感測器
  for (const [idx, entry] of xChipElements.entries()) {
    const isOn = Boolean(x[idx]);
    if (entry.isEms) {
      entry.chip.className = isOn ? 'x-chip on' : 'x-chip ems-trip';
    } else {
      entry.chip.className = isOn ? 'x-chip on' : 'x-chip';
    }
  }

  // Y 控制按鈕狀態
  for (const [idx, btn] of yButtonElements.entries()) {
    btn.classList.toggle('active', Boolean(y[idx]));
  }
}

// ============================================================================
// WebSocket 雙向通訊（嚴禁假計時器）
// ============================================================================
let socket = null;

function buildWebSocketUrl() {
  const proto = window.location.protocol === 'https:' ? 'wss:' : 'ws:';
  return `${proto}//${window.location.host}/ws`;
}

function sendJson(payload) {
  if (!socket || socket.readyState !== WebSocket.OPEN) {
    return false;
  }
  socket.send(JSON.stringify(payload));
  runtimeState.txCount += 1;
  updateCounterDisplay();
  return true;
}

function sendForceY(pointIndex, turnOn, displayLabel) {
  const req = {
    type: 'forceY',
    pointIndex,
    turnOn
  };

  if (!sendJson(req)) {
    dom.ackBanner.className = 'ack-banner ack-reject';
    dom.ackBanner.textContent = 'WebSocket 尚未連線，無法送出 forceY 指令。';
    appendPacketLog('ERR', `未連線，略過 ${displayLabel}`);
    return;
  }

  appendPacketLog('TX', `forceY ${displayLabel} -> ${turnOn ? 'ON' : 'OFF'}`);
}

function handleCommandAck(ack) {
  runtimeState.lastAck = ack;
  const addr = ack.pointIndex >= 8 ? `Y${ack.pointIndex + 2}` : `Y${ack.pointIndex}`;
  const statusText = ack.accepted ? '允許' : '拒絕';
  dom.ackBanner.className = `ack-banner ${ack.accepted ? 'ack-ok' : 'ack-reject'}`;
  dom.ackBanner.textContent = `[${statusText}] ${addr} -> ${ack.turnOn ? 'ON' : 'OFF'}：${ack.message}`;
  appendPacketLog(ack.accepted ? 'RX' : 'ERR', `commandAck ${addr} ${statusText}: ${ack.message}`);
}

function connectWebSocket() {
  if (runtimeState.wsConnecting || (socket && socket.readyState === WebSocket.OPEN)) {
    return;
  }

  runtimeState.wsConnecting = true;
  runtimeState.lastReconnectAttemptMs = performance.now();
  setWsStatus('connecting', 'WebSocket 連線中...');

  const wsUrl = buildWebSocketUrl();
  const ws = new WebSocket(wsUrl);
  socket = ws;

  ws.addEventListener('open', () => {
    runtimeState.wsConnecting = false;
    runtimeState.wsConnected = true;
    setWsStatus('online', 'WebSocket 已連線');
    appendPacketLog('RX', `已連線至 ${wsUrl}`);
    runtimeState.lastPingSentPerfMs = performance.now();
    sendJson({ type: 'ping', timestampUtcMs: Date.now() });
  });

  ws.addEventListener('message', (event) => {
    runtimeState.rxCount += 1;
    runtimeState.lastPacketTime = Date.now();
    updateCounterDisplay();

    let msg = null;
    try {
      msg = JSON.parse(event.data);
    } catch {
      appendPacketLog('ERR', '收到無效 JSON 封包');
      return;
    }

    if (msg.type === 'epsonLog') {
      appendEpsonLog(msg.message || '');
      return;
    }

    if (msg.type === 'plcState') {
      runtimeState.lastState = msg;
      computeTargetsFromState(msg);
      updateSignalAndSensorLights(msg);
      updateHudFromState(msg);
      if (runtimeState.rxCount <= 3 || runtimeState.rxCount % 25 === 0) {
        appendPacketLog('RX', `plcState ${msg.phase} (${msg.pollLatencyMs}ms)`);
      }
    } else if (msg.type === 'commandAck') {
      handleCommandAck(msg);
    } else if (msg.type === 'pong') {
      if (typeof msg.timestampUtcMs === 'number') {
        const rtt = Math.max(0, Date.now() - msg.timestampUtcMs);
        runtimeState.wsRttMs = rtt;
        dom.wsRtt.textContent = `${rtt} ms`;
      }
    }
  });

  ws.addEventListener('close', () => {
    runtimeState.wsConnecting = false;
    runtimeState.wsConnected = false;
    setWsStatus('offline', 'WebSocket 已斷線（機構靜止）');
  });

  ws.addEventListener('error', () => {
    runtimeState.wsConnecting = false;
    runtimeState.wsConnected = false;
    setWsStatus('offline', 'WebSocket 連線異常');
  });
}

dom.btnReconnect.addEventListener('click', () => {
  if (socket) {
    try {
      socket.close();
    } catch {
      // 忽略關閉例外
    }
    socket = null;
  }
  runtimeState.wsConnected = false;
  runtimeState.wsConnecting = false;
  connectWebSocket();
});

// ============================================================================
// requestAnimationFrame 渲染與平滑插值（斷線或未收狀態時機構完全靜止）
// ============================================================================
function lerpScalar(current, target, alpha) {
  return current + (target - current) * alpha;
}

function updateMechanismsFromLatestState(dtSeconds) {
  const alpha = Math.min(1, dtSeconds * 12);

  // 整列盤與輸送帶紋理/滾輪僅於位移插值期間連動，到達目標後立即停止
  const prevTrayX = rig.trayGroup.position.x;
  const nextTrayX = lerpScalar(prevTrayX, poseTargets.trayX, alpha);
  const trayDelta = nextTrayX - prevTrayX;
  rig.trayGroup.position.x = nextTrayX;

  if (Math.abs(trayDelta) > 0.0004) {
    if (rig.beltTexture) {
      rig.beltTexture.offset.x += trayDelta * 0.45;
    }
    for (const roller of rig.rollers) {
      roller.rotation.z -= trayDelta * 2.4;
    }
  }

  // 頂料缸 A
  rig.cylARod.position.y = lerpScalar(rig.cylARod.position.y, poseTargets.cylAY, alpha);

  // X-Z 機械手臂 B / C / 翻轉 Y4 / 夾爪 D
  rig.slideBGroup.position.z = lerpScalar(rig.slideBGroup.position.z, poseTargets.slideBZ, alpha);
  const localColTargetY = poseTargets.colCY - rig.slideBGroup.position.y;
  rig.colCGroup.position.y = lerpScalar(rig.colCGroup.position.y, localColTargetY, alpha);
  rig.postureFlipGroup.rotation.z = lerpScalar(
    rig.postureFlipGroup.rotation.z,
    poseTargets.flipAngle,
    alpha
  );

  rig.jawLeft.position.x = lerpScalar(rig.jawLeft.position.x, -poseTargets.jawOffset, alpha);
  rig.jawRight.position.x = lerpScalar(rig.jawRight.position.x, poseTargets.jawOffset, alpha);

  // 黑色分流推桿 (Y7)
  rig.divertPusherRod.position.z = lerpScalar(
    rig.divertPusherRod.position.z,
    poseTargets.pusherZ,
    alpha
  );

  // 依最新狀態同步工件 3D 位置
  updateWorkpieceVisual(runtimeState.lastState);
}

function renderLoop(nowPerfMs) {
  const dtSeconds = Math.min(0.05, Math.max(0.001, (nowPerfMs - runtimeState.lastFramePerfMs) / 1000));
  runtimeState.lastFramePerfMs = nowPerfMs;

  // 若未連線則於主渲染迴圈節流重連（不使用計時器）
  if (!runtimeState.wsConnected && !runtimeState.wsConnecting) {
    if (nowPerfMs - runtimeState.lastReconnectAttemptMs >= 2000) {
      connectWebSocket();
    }
  } else if (runtimeState.wsConnected && nowPerfMs - runtimeState.lastPingSentPerfMs >= 5000) {
    runtimeState.lastPingSentPerfMs = nowPerfMs;
    sendJson({ type: 'ping', timestampUtcMs: Date.now() });
  }

  // 關鍵規定：僅在連線中且已收到 plcState 時才朝目標插值；斷線或無狀態時機構靜止不動
  if (runtimeState.wsConnected && runtimeState.lastState !== null) {
    updateMechanismsFromLatestState(dtSeconds);
  }

  if (controls) {
    controls.update();
  }
  if (renderer && scene && camera) {
    renderer.render(scene, camera);
  }

  requestAnimationFrame(renderLoop);
}

// ============================================================================
// 視覺辨識 (Google Teachable Machine) 與入料槽工件佇列
// ============================================================================
const TM_MODEL_URL = 'https://teachablemachine.withgoogle.com/models/9qTK8X4ar/';
const visionState = {
  active: false,
  model: null,
  webcam: null,
  rafId: 0,
  lastClass: null,
  lastLightKey: null,
  infeedItems: [],
  infeedGroup: null
};

function getDesiredLightsForClass(className) {
  const key = (className || '').trim().toLowerCase();
  if (key === 'blue') {
    return { key: 'blue', rl: false, yl: false, gl: true, text: '亮綠燈 (Y17)' };
  }
  if (key === 'red') {
    return { key: 'red', rl: true, yl: false, gl: false, text: '亮紅燈 (Y15)' };
  }
  if (key === 'silve' || key === 'silver') {
    return { key: 'silve', rl: false, yl: true, gl: false, text: '亮黃燈 (Y16)' };
  }
  return { key: 'null', rl: false, yl: false, gl: false, text: '不亮燈 (全滅)' };
}

function syncVisionLightsToPlc(desired) {
  if (!runtimeState.wsConnected) return;
  if (visionState.lastLightKey === desired.key) return;
  visionState.lastLightKey = desired.key;

  const y = runtimeState.lastState?.y;
  if (!y || y[Y_INDEX.RL] !== desired.rl) {
    sendForceY(Y_INDEX.RL, desired.rl, `視覺(${desired.key}) -> Y15 紅燈`);
  }
  if (!y || y[Y_INDEX.YL] !== desired.yl) {
    sendForceY(Y_INDEX.YL, desired.yl, `視覺(${desired.key}) -> Y16 黃燈`);
  }
  if (!y || y[Y_INDEX.GL] !== desired.gl) {
    sendForceY(Y_INDEX.GL, desired.gl, `視覺(${desired.key}) -> Y17 綠燈`);
  }
}

async function visionLoop() {
  if (!visionState.active || !visionState.webcam || !visionState.model) return;
  visionState.webcam.update();
  const predictions = await visionState.model.predict(visionState.webcam.canvas);
  let best = predictions[0];
  for (let i = 1; i < predictions.length; i++) {
    if (predictions[i].probability > best.probability) {
      best = predictions[i];
    }
  }

  const resultEl = document.getElementById('vision-result');
  const lightEl = document.getElementById('vision-light-status');
  if (best) {
    visionState.lastClass = best.className;
    const pct = Math.round(best.probability * 100);
    const desired = getDesiredLightsForClass(best.className);
    if (resultEl) resultEl.textContent = `辨識結果：${best.className} (${pct}%)`;
    if (lightEl) lightEl.textContent = `燈號：${desired.text}`;
    syncVisionLightsToPlc(desired);
  }

  if (visionState.active) {
    visionState.rafId = requestAnimationFrame(visionLoop);
  }
}

async function toggleVision() {
  const btn = document.getElementById('btn-vision-toggle');
  const container = document.getElementById('vision-webcam-container');
  const resultEl = document.getElementById('vision-result');
  const lightEl = document.getElementById('vision-light-status');

  if (visionState.active) {
    visionState.active = false;
    if (visionState.rafId) cancelAnimationFrame(visionState.rafId);
    if (visionState.webcam) {
      await visionState.webcam.stop();
      visionState.webcam = null;
    }
    if (container) {
      container.innerHTML = '';
      container.classList.add('hidden');
    }
    visionState.lastLightKey = null;
    if (btn) btn.textContent = '啟動視覺辨識';
    if (resultEl) resultEl.textContent = '辨識結果：已停止';
    if (lightEl) lightEl.textContent = '燈號：待機';
    return;
  }

  if (typeof window.tmImage === 'undefined') {
    if (resultEl) resultEl.textContent = '錯誤：Teachable Machine 程式庫未載入';
    return;
  }

  try {
    if (btn) btn.disabled = true;
    if (resultEl) resultEl.textContent = '載入模型中...';
    if (!visionState.model) {
      visionState.model = await window.tmImage.load(
        `${TM_MODEL_URL}model.json`,
        `${TM_MODEL_URL}metadata.json`
      );
    }

    const webcam = new window.tmImage.Webcam(200, 200, true);
    await webcam.setup();
    await webcam.play();
    visionState.webcam = webcam;
    visionState.active = true;
    visionState.lastLightKey = null;

    if (container) {
      container.innerHTML = '';
      container.appendChild(webcam.canvas);
      container.classList.remove('hidden');
    }
    if (btn) btn.textContent = '停止視覺辨識';
    visionState.rafId = requestAnimationFrame(visionLoop);
  } catch (err) {
    if (resultEl) resultEl.textContent = `視覺啟動失敗：${err.message || err}`;
  } finally {
    if (btn) btn.disabled = false;
  }
}

function getWorkpieceColorHex(className) {
  const key = (className || '').trim().toLowerCase();
  if (key === 'blue') return 0x2563eb;
  if (key === 'red') return 0xdc2626;
  return 0xcbd5e1; // Silve / 預設銀色
}

function addWorkpieceToInfeed() {
  if (!scene) return;
  if (!visionState.infeedGroup) {
    visionState.infeedGroup = new THREE.Group();
    // 預備進料台（對應實體模擬器左側 CenterTable）
    const tableMesh = new THREE.Mesh(
      new THREE.BoxGeometry(1.5, 0.22, 0.9),
      new THREE.MeshStandardMaterial({ color: 0x1e4e68, metalness: 0.35, roughness: 0.6 })
    );
    tableMesh.position.set(0, 0.72, POS.FEED_Z + 1.05);
    tableMesh.receiveShadow = true;
    visionState.infeedGroup.add(tableMesh);
    scene.add(visionState.infeedGroup);
  }

  const idx = visionState.infeedItems.length;
  const key = (visionState.lastClass || '').trim().toLowerCase();
  const isRed = key === 'red';
  const colorHex = getWorkpieceColorHex(visionState.lastClass);
  const geom = isRed
    ? new THREE.CylinderGeometry(0.24, 0.24, 0.30, 24)
    : new THREE.BoxGeometry(0.46, 0.24, 0.46);
  const mesh = new THREE.Mesh(
    geom,
    new THREE.MeshStandardMaterial({
      color: colorHex,
      metalness: colorHex === 0xcbd5e1 ? 0.82 : 0.22,
      roughness: colorHex === 0xcbd5e1 ? 0.24 : 0.45
    })
  );
  mesh.position.set((idx % 3 - 1) * 0.46, 0.98 + Math.floor(idx / 3) * 0.28, POS.FEED_Z + 1.05);
  mesh.castShadow = true;
  mesh.receiveShadow = true;

  visionState.infeedGroup.add(mesh);
  visionState.infeedItems.push(mesh);

  const countEl = document.getElementById('infeed-count');
  if (countEl) countEl.textContent = String(visionState.infeedItems.length);
}

function clearInfeedWorkpieces() {
  if (visionState.infeedGroup) {
    while (visionState.infeedItems.length > 0) {
      const child = visionState.infeedItems.pop();
      visionState.infeedGroup.remove(child);
    }
  }
  const countEl = document.getElementById('infeed-count');
  if (countEl) countEl.textContent = '0';
}

function initVisionAndInfeedControls() {
  const btnVision = document.getElementById('btn-vision-toggle');
  if (btnVision) btnVision.addEventListener('click', toggleVision);

  const btnAdd = document.getElementById('btn-add-workpiece');
  if (btnAdd) btnAdd.addEventListener('click', addWorkpieceToInfeed);

  const btnClear = document.getElementById('btn-clear-workpiece');
  if (btnClear) btnClear.addEventListener('click', clearInfeedWorkpieces);

  const btnStRst = document.getElementById('btn-st-rst');
  if (btnStRst) {
    btnStRst.addEventListener('click', () => {
      if (!runtimeState.wsConnected) {
        appendPacketLog('ERR', 'WebSocket 未連線，無法送出 ST/RST 指令');
        return;
      }
      sendJson({ type: 'stRst' });
      appendPacketLog('TX', '送出 ST/RST (X16) 啟動/復歸脈衝');
    });
  }

  const epsonCmdMap = [
    ['btn-epson-feed-all', 'START_FEED'],
    ['btn-epson-feed-red', 'FEED:RED'],
    ['btn-epson-feed-silver', 'FEED:SILVER'],
    ['btn-epson-feed-blue', 'FEED:BLUE']
  ];
  for (const [id, cmd] of epsonCmdMap) {
    const btn = document.getElementById(id);
    if (btn) {
      btn.addEventListener('click', () => {
        if (!runtimeState.wsConnected || !runtimeState.lastState?.epsonConnected) {
          appendPacketLog('ERR', 'Epson 手臂尚未連線至 Server，必須連線成功才可動作');
          return;
        }
        sendJson({ type: 'epsonFeed', command: cmd });
        appendPacketLog('TX', `送出 Epson 進料指令：${cmd}`);
      });
    }
  }
}

// ============================================================================
// 啟動入口
// ============================================================================
initHudControls();
initVisionAndInfeedControls();
initThreeScene();
connectWebSocket();
requestAnimationFrame(renderLoop);
