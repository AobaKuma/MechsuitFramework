# Exosuit 框架更新計畫（草案）

> 狀態：P0–P4 已實作（未提交，見 §9.1–§9.5），剩餘待決定見 §12.3　｜　建立：2026-12-18　｜　範圍：框架本體（`Exosuit.dll` + 1.6/1.7 Defs）
> 原則：**功能由框架提供，開關由模塊決定**。內容模組只要在 Core 槽的核心框架 XML 掛上「能力」，就能啟用對應功能，不必寫 C#。

---

## 0. 一覽

| # | 功能 | 由誰提供 | 主要依賴 | 階段 |
|---|------|----------|----------|------|
| F0 | 模塊能力系統（Capability） | 框架 | — | P0 |
| F0 | 龍門架對接模式（Docking） | 龍門架 | — | P0 |
| F0 | Mod 設定（`ExosuitSettings`） | 框架 | — | P0 |
| F0 | 龍門架種類與功能旗標（§2.5） | 龍門架 `BayExtension` | — | P0 |
| F0 | 統一登機時間（§2.6） | 核心屬性 + 龍門架倍率 + 情境倍率 | — | P0 |
| F0 | 駕駛員彈出共用流程（§2.7） | 框架 | — | P0 |
| F0 | 通用上下機事件（§2.8） | 框架 | — | P0 |
| A | 隨時隨地上下機（野外停機 3×3，可被攻擊、奪取，可當掩體） | 核心能力 `MF_Cap_FieldBoarding` | 能力系統 | P2 |
| B | 上機後不能下機（永久鎖定，對接時可強制分離） | 核心 `ExosuitExt.CanGearOff=false` 或核心能力 `MF_Cap_PermanentLink` | 能力系統、對接 | P2 |
| C | 龍門架協助登機（無法行動的殖民者由搬運者或醫生送上機） | 龍門架 + 核心能力 `MF_Cap_MobilityAssist` | 能力系統、對接 | P3 |
| D | 無人駕駛（可徵召直控，與真人駕駛不互斥） | 核心能力 `MF_Cap_Unmanned` + 龍門架出擊/召回 | 能力系統、對接、戰損 | P4（先做 spike） |
| E | 模塊完全損壞（0% 後只能拆除回收，回收比例沿用原版建築拆除；核心歸零進入可拖回的癱瘓狀態） | 框架（可在設定關閉） | Mod 設定 | P1 |
| E+ | 敵方癱瘓機體的鹵獲（§7.5） | 框架（設定 `enemyFrameCapture`） | E | P1 |
| F | 結構值護甲的原版戰鬥平衡（mod setting，**預設啟用均衡模式**） | 框架 | Mod 設定 | P1 |

建議的組合範例（給內容模組參考，能力都掛在核心上）：

- **無畏型（Dreadnought）**：核心同時帶 `PermanentLink` + `MobilityAssist`。傷殘老兵被抬上龍門架後永久封入機體。
- **偵察外骨骼**：核心帶 `FieldBoarding`，可以在野外下機休息，之後回到原地再上機。
- **AI 護衛機**：核心帶 `Unmanned`，可以無人出擊並徵召操作，也可以讓殖民者登機，由 AI 從旁輔助。

---

## 1. 現況盤點

### 1.1 可以直接沿用的部分

| 現有機制 | 位置 | 用在 |
|----------|------|------|
| 上機 `GearUp` / 下機 `GearDown` | [Building_MaintenanceBay.cs:715](../Thing/Building_MaintenanceBay.cs#L715)、[:760](../Thing/Building_MaintenanceBay.cs#L760) | A、B、C、D 共用 |
| `ExosuitExt.CanGearOff`（**已定義但沒有任何地方讀取**） | [ExosuitExt.cs:14](../Extensions/ExosuitExt.cs#L14) | B：直接接上 |
| 臨時停機點 `MF_Building_ParkingSpot`（不能整備，登機較慢） | `1.6/Defs/BuildingDefs.xml` | A：野外停機的原型 |
| 龍門架假人 Dummy（不存檔、每次讀檔重建；模塊經 ThingOwner 直接放入，不走 `Wear()`） | [Building_MaintenanceBay.Dummy.cs](../Thing/Building_MaintenanceBay.Dummy.cs)、[GantryDummyUtility.cs](../Utils/GantryDummyUtility.cs) | C：繞過缺肢檢查；D：無人機載體 |
| 把倒地的駕駛員搬回龍門架並下機 | [JobDriver_TakeToMaintenanceBay.cs](../Job/JobDriver_TakeToMaintenanceBay.cs) | C：反向流程的範本 |
| 「與機體共事」時段：自動上機／下機 | [JobGiver_Work_GetPriority_Patch.cs](../HarmonyPatches/JobGiver_Work_GetPriority_Patch.cs) | A、B：要納入下機判定 |
| 機體內睡眠 `WG_SleepInWalkerCore`，禁止穿著機體上床 | [Pawn_JobTraceker.cs](../HarmonyPatches/Pawn_JobTraceker.cs)、[RestUtility_CanUseBedNow.cs](../HarmonyPatches/RestUtility_CanUseBedNow.cs) | B：長期待在機體內 |
| 殘骸 `Building_Wreckage`（裝 pawn 和模塊的容器） | [Exosuit_Core.cs:205](../Thing/Exosuit_Core.cs#L205) | E：擊毀後的回收 |
| 可脫離模塊（耐久剩 1 時彈出） | [CompSuitModule_Ejectable.cs](../Comp/CompSuitModule_Ejectable.cs) | E：要和完全損壞的判定錯開 |
| 速度改由機體決定（`StatPart_MoveSpeed` 直接覆寫 MoveSpeed） | [StatPart_MoveSpeed.cs](../Stat/StatPart_MoveSpeed.cs) | C：駕駛員不再倒地後，移動速度直接由機體決定 |

### 1.2 原版限制（已對照原始碼確認）

| 限制 | 原版程式 | 影響 |
|------|----------|------|
| 倒地條件 = `InPainShock` 或 `!CanBeAwake` 或「無法移動」 | `Pawn_HealthTracker.ShouldBeDowned` | C：斷腿／脊椎傷的人，只要穿上機體不讓 Moving 為 0 就不會倒地 |
| Hediff 的 `capMods` 只在**基礎值 > 0** 時才套用 | `PawnCapacityUtility.CalculateCapacityLevel`（`if (num > 0f)`） | C：雙腿都沒了 Moving = 0，**任何 hediff 都救不回來**，只能用 Harmony |
| `Wear()` 會檢查 `HasPartsToWear`、生物編碼、`PawnCanWear`，不合就印 warning 並直接 return | `Pawn_ApparelTracker.Wear` | C：缺腿的人穿不上腿部模塊，要改走 ThingOwner 直放 |
| 人形病患要 `InBed()` 才能被別人治療 | `WorkGiver_Tend.GoodLayingStatusForTend` | B：機體內的駕駛員又不能上床，等於**永遠只能自療**，必須補上 |
| 護甲：差值 `m = max(護甲 − 穿甲, 0)`，`P(無傷) = m/2`，`P(減半) = m/2`，其餘全傷 | `ArmorUtility.ApplyArmor` | F：m ≥ 2 時 100% 無傷 |

### 1.3 順手修

- **電力判斷寫反了**：[Building_MaintenanceBay.cs:688](../Thing/Building_MaintenanceBay.cs#L688) `if (PowerOn) return "NoPower"`，有電時反而拒絕上機。框架內建的龍門架沒有 `CompPowerTrader` 所以沒發作，但子模組替龍門架加上電力就會中招。
- **修理會把 0 HP 模塊修回來**：[Building_MaintenanceBay.cs:125](../Thing/Building_MaintenanceBay.cs#L125) 只判斷 `HP < MaxHP`。E 實作前必須先排除已完全損壞的模塊，`Building_AutoRepairArm` 也一樣。
- `BayExtension` 的 TODO 註解（canRepair/canLoad 已經接上 XML，可以清掉）。

---

## 2. 基礎建設（P0）

### 2.1 模塊能力系統

**目標**：模塊或核心在 XML 宣告「我提供某某能力」，框架在上機、重算模塊、Gizmo、下機判定等時機自動處理。

**資料結構**

```csharp
// 能力本身：身分 + 行為
public class ModuleCapabilityDef : Def
{
    public Type workerClass = typeof(CapabilityWorker);
    public bool persistsWhenWrecked = false;   // 模塊完全損壞後是否仍生效（見 E）
    public CapabilityWorker Worker { get; }    // 延遲建立
}

// 能力參數：掛在模塊上，寫法同 CompProperties
public class CapabilityProps
{
    public ModuleCapabilityDef def;
}
public class CapabilityProps_FieldBoarding : CapabilityProps
{
    public float boardingTimeFactor = 1.5f;   // 乘在 §2.6 的登機時間上
}

// 行為鉤子：全部有預設實作，子類只覆寫需要的部分
public class CapabilityWorker
{
    public virtual AcceptanceReport CanGearUp(Pawn pilot, Building_MaintenanceBay bay, CapabilitySet set) => true;
    public virtual AcceptanceReport CanGearDown(Pawn pilot, CapabilitySet set) => true;
    public virtual void Notify_GearedUp(Pawn pilot, Exosuit_Core core) { }
    public virtual void Notify_GearedDown(Pawn pilot, Building_MaintenanceBay bay) { }
    public virtual IEnumerable<Gizmo> GetPilotGizmos(Pawn pilot, Exosuit_Core core) { yield break; }
    public virtual IEnumerable<Gizmo> GetGantryGizmos(Building_MaintenanceBay bay, CapabilitySet set) { yield break; }
    public virtual IEnumerable<StatDrawEntry> SpecialDisplayStats(CapabilityProps props) { yield break; }
}
```

**掛載位置（已決定：Core 槽）**

- 不新增 Cockpit 槽，現有內容模組的 `supportedSlots` 不必修改。
- 能力的正式來源是 Core 槽的核心框架：核心本身的 `CompProperties_ExosuitModule.capabilities`，或核心的 `ExosuitExt.grantedCapabilities`，兩種寫法效果相同。
- **換核心就是換能力**。這直接沿用既有的「替換核心並保留其他模塊」（`RequestInstallModule(module, keepModulesOnCoreReplace)`）。
- 框架程式不禁止非核心模塊帶能力，保留給子模組彈性運用。但官方範例和文件一律寫在核心上，ITab 也以核心為主來顯示。

**XML 寫法**

```xml
<!-- 核心框架（Core 槽） -->
<li Class="Exosuit.CompProperties_ExosuitModule">
  <ItemDef>...</ItemDef>
  <occupiedSlots><li>Core</li></occupiedSlots>
  <capabilities>
    <li Class="Exosuit.CapabilityProps_FieldBoarding">
      <def>MF_Cap_FieldBoarding</def>
      <boardingTimeFactor>1.2</boardingTimeFactor>
    </li>
  </capabilities>
</li>

<!-- 或寫在核心的 ExosuitExt 上（效果相同） -->
<li Class="Exosuit.ExosuitExt">
  <grantedCapabilities>
    <li><def>MF_Cap_PermanentLink</def></li>
  </grantedCapabilities>
</li>
```

**彙整**

- `Exosuit_Core.Capabilities`（`CapabilitySet`）在 `ModuleRecache()` 時重建：來源是核心的 `grantedCapabilities`、核心自己的 `capabilities`，以及其他未完全損壞的模塊（如果有）。核心癱瘓時（§7.4），除了 `persistsWhenWrecked` 的能力之外全部失效。
- 龍門架上的 Dummy 也建一份預覽，在 `TryUpdateCache` 時重建，讓玩家**上機前**就看得到「這台是永久鎖定」等資訊。
- 同一能力有多個來源時，交給 worker 合併（例如 `boardingTimeFactor` 取最小值）。
- 查詢 API：`pawn.HasCapability(def)`、`core.Capabilities.TryGet<T>(def, out props)`。
- 舊欄位相容：`ExosuitExt.CanGearOff == false` 視為隱含 `MF_Cap_PermanentLink`。
- 駕駛員 Gizmo 從 `Exosuit_Core.GetWornGizmos` 產出，龍門架 Gizmo 從 `Building_MaintenanceBay.GetGizmos` 產出；ITab 與資訊卡列出能力。

### 2.2 龍門架對接模式（Docking）

**目標**：駕駛員**不下機**就站進龍門架，接受修理、裝彈和治療。B（永久鎖定一定要有）、C（倒地駕駛員回廠）和 D（無人機回廠補給）都靠它。

- `Building_MaintenanceBay.DockedPilot`（`Scribe_References` 存檔）。
- 新 Job `WG_DockAtGantry`：走到 `bay.Position` → 面向龍門架 → 持續待機的 toil（參考 `JobDriver_StandAndRest`）。整備完成、被徵召或玩家下令時離開。
- **整備對象抽象化**（主要的重構量）：
  - `Pawn MaintenanceSubject => DockedPilot ?? Dummy`
  - `IEnumerable<Apparel> SubjectModules`、`Exosuit_Core SubjectCore`
  - 改用新抽象：`NeedRepair`、`Repair`、`GetAllNeedReload`、`GetFirstNeedClearAmmoBackpack`、各 WorkGiver 和 JobDriver（修理、裝彈、清空彈藥背包）。
  - `HasGearCore` 維持原意（架上有沒有空機體）。新增 `IsOccupied => HasGearCore || DockedPilot != null`，並讓 `GetClosestBay` 等搜尋排除已對接的龍門架。
- **醫療**：Harmony 補 `WorkGiver_Tend.GoodLayingStatusForTend`，對接中的駕駛員視同在床上。
- **手術（已查證：原版同樣要求在床上）**：`Pawn.CurrentlyUsableForBills` 不在床上就回傳 false。補這個方法讓對接中的駕駛員可以動手術（裝義肢、取出異物等），永久鎖定的駕駛員因此不會被永久排除在手術之外。
  - 手術成功率原本的床位加成，改讀龍門架的 `SurgerySuccessChanceFactor`。原版在哪裡讀取床位加成要另外確認。
  - 只有 `canTreat` 的龍門架可以動手術（§2.5）。
- **對接時換模塊**：第一版不開放（必須下機），P2 開放，規格見 §2.2.1。

#### 2.2.1 對接時更換模塊（P2）

這是永久鎖定機體唯一的換裝途徑，一般機體也可以用來「不下機換武器」。

- **條件**：駕駛員已對接，龍門架有 `canSwapModulesDocked`（§2.5）。
- **工作佇列**：沿用既有的 `ModuleWorkRequest` 佇列，改成以 `MaintenanceSubject` 為對象。`RequestInstallModule` 和 `RequestRemoveModule` 在對接時操作的是駕駛員身上的模塊；模塊來源同樣是連結的倉儲（`FindModuleInStorage`）。
- **可以換的模塊**：
  - 非核心模塊（包括武器模塊）。換下武器模塊時沿用 `GearDown` 的做法：如果該模塊武器正被駕駛員拿著，先卸下武器。
  - **核心不走這條路**。對接時更換核心一律走強制分離的工作（§4）：新核心是永久核心時，分離後立即重新封入，後遺症程度由能力參數決定；新核心不是永久核心時，就等同一般的強制分離。
- **檢查**：沿用 `CanWearAllModules`（MobilityAssist 照樣跳過缺肢檢查）和 `CalculateProjectedLoad`，載重改用駕駛員目前的機體計算。
- **每完成一筆就重算**：執行 `ModuleRecache`，能力、能力下限和載重立即更新（`Notify_CapacityLevelsDirty`）。
- **中斷處理**：換到一半時駕駛員被徵召或離開對接，`CleanupInvalidPendingWork` 會取消這個對象的所有待處理工作；搬運中的模塊在 Job 失敗時掉在龍門架旁。
- 多人遊戲：請求與取消一律走 `[SyncMethod]`。

### 2.3 下機判定統一入口

新增 `MechUtility.CanGearOff(Pawn pilot, out string reason)`，依序檢查舊欄位 `CanGearOff` 和每個能力 worker 的 `CanGearDown`。以下入口全部改走這個判定：

- [Patch_Pawn_GetGizmos.cs](../HarmonyPatches/Patch_Pawn_GetGizmos.cs)：下機 Gizmo 改成 disabled 並顯示原因。
- [Building_MaintenanceBay.GetFloatMenuOptions](../Thing/Building_MaintenanceBay.cs#L594)：右鍵進入龍門架的下機分支。
- [JobGiver_Work_GetPriority_Patch.cs](../HarmonyPatches/JobGiver_Work_GetPriority_Patch.cs)：時段切換時的自動下機（`TryMakeJob_GearOff`）。
- `JobDriver_GetOffWalkerCore` / `JobDriver_ReturnToBay`：`TryMakePreToilReservations` 也擋一次，多一層防線。
- `JobDriver_TakeToMaintenanceBay`：不能下機時改成「搬回並對接」。
- `GearDown()` 本身：最後防線，擋下並記 log。
- 功能 A 的原地下機。

### 2.4 Mod 設定

主程式目前**沒有** `ModSettings`（只有 CE 附屬組件的 `AmmoMixGlobalPresets`）。新增 `ExosuitSettings`，由 `ExosuitMod.GetSettings` 讀取，並實作 `DoSettingsWindowContents`。分頁：

1. 戰鬥平衡（F）
2. 模塊損毀與鹵獲（E、§7.5）
3. 停機與登機（上鎖破解倍率、敵方奪取機率，§3、§2.6）
4. 無人駕駛（返航門檻、警戒自動出擊，§6.4）

設定是全域值（不跟存檔走）。多人遊戲時所有玩家的設定必須一致，否則戰鬥隨機數會不同步，要寫進說明。

### 2.5 龍門架種類與功能旗標

目前 `BayExtension` 只有 `canRepair`、`canLoad`、`canStyle`。新功能各自假設「哪種龍門架能做什麼」，所以要統一成旗標。各功能只查旗標，不寫死 def 或類別。

| 旗標 | 意義 | 整備龍門架 | 停機點 | 野外停機點 |
|------|------|:---:|:---:|:---:|
| `canRepair` / `canLoad` / `canStyle` | 既有的修理、裝彈、外觀 | ✓ | ✗ | ✗ |
| `canDock` | 可對接（§2.2） | ✓ | ✓ | ✗ |
| `canTreat` | 對接時可治療、動手術 | ✓ | ✓ | ✗ |
| `canSwapModulesDocked` | 對接時可換模塊（§2.2.1） | ✓ | ✗ | ✗ |
| `canAssistBoarding` | 可協助登機（§5） | ✓ | ✓ | ✓ |
| `canDeployUnmanned` | 可無人出擊並作為母港（§6） | ✓ | ✗ | ✗ |
| `acceptsDisabledFrame` | 可收容拖回的癱瘓機體（§7.4） | ✓ | ✗ | ✗ |
| `canForceSeparate` | 可強制分離或更換核心（§4） | ✓ | ✗ | ✗ |
| `isTemporary` | 機體開走後自行移除 | ✗ | ✗ | ✓ |
| `boardingTimeFactor` | 登機時間倍率（§2.6） | 依工作速度 | 依工作速度 | 依能力參數 |

- 野外停機點不能對接，因為它只在「架上有機體」時才存在，而對接需要龍門架是空的。
- **相容現有內容模組**：新旗標是可空值。沒填時由舊旗標推導：`canDock`、`canTreat`、`canAssistBoarding` 跟著 `canRepair || canLoad`；其餘跟著 `canRepair`。這樣子模組既有的整備龍門架不必修改 XML，就會自動支援新功能。
- 龍門架的檢視字串列出它支援的功能，玩家才知道某座龍門架為什麼不能做某件事。

### 2.6 統一的登機時間

目前寫死在兩個 JobDriver（`JobDriver_GetInWalkerCore.Wait`、`JobDriver_GetOffWalkerCore.Wait`）：`200 + 200 × (1 − 龍門架工作速度)`。新功能又各自寫了登機時間，所以統一成一個入口：

```csharp
int MechUtility.GetBoardingTicks(Pawn pilot, Exosuit_Core core, BoardingContext ctx, Building_MaintenanceBay bay = null)
```

- **基礎值**：核心的新 StatDef `MF_BoardingTicks`（預設 200，等於現行基礎值），內容模組可以讓大型機體登機更久。
- **龍門架倍率**：`boardingTimeFactor`，預設 `2 − 工作速度`，和現行公式的結果完全相同，現有平衡不變。
- **情境倍率**（`BoardingContext`）：

  | 情境 | 倍率來源 |
  |------|----------|
  | 龍門架上機、下機 | ×1 |
  | 原地下機、原地上機（§3） | `FieldBoarding` 的 `boardingTimeFactor` |
  | 協助登機（§5） | `MobilityAssist` 的 `assistedBoardingFactor`（要固定駕駛員，所以較慢） |
  | 敵方破解上鎖的停機點（§3） | 設定 `lockHackMultiplier` |
  | 殖民者登上已部署的無人機（§6.3） | 同原地上機 |

- **駕駛員倍率（可選）**：pawn 的 StatDef `MF_PilotBoardingSpeed`（預設 1，受操作能力影響），讓義肢、特性等可以加快登機。
- 所有顯示登機時間的地方（Gizmo 說明、進度條、ITab）都呼叫這個入口，不各自計算。
- 強制分離屬於醫療工作，用自己的工作量（§4），不經過這個入口。

### 2.7 駕駛員彈出的共用流程

核心癱瘓、強制分離、擊毀進殘骸、AI 接管返航時暫存駕駛員，都是「把駕駛員和模塊分開」。統一成：

```csharp
void MechUtility.EjectPilot(Pawn pilot, EjectReason reason, IThingHolder moduleDestination, EjectOptions options)
```

依序執行：

1. **權限**：永久鎖定的駕駛員只接受 `ForcedSeparation`、`Destroyed`；遇到 `CoreDisabled` 時改成套用 `MF_FrameDisabled`（§7.4），不彈出。
2. **武器**：卸下模塊武器（同 `GearDown` 對 `CompModuleWeapon` 的處理）。駕駛員自己的武器保留，再跑一次 `WeaponDropCheck`。
3. **模塊**：經 `RemoveExosuit` 移進 `moduleDestination`：可能是癱瘓機體的容器、龍門架的 Dummy、殘骸的 `moduleContainer`，或無人機 pawn。
4. **落點**：半徑 2 內第一個可站立的格子，避開癱瘓機體或停機點本身的佔地；找不到就留在原格。`AITakeover` 不落地，直接放進無人機的內部容器。
5. **傷害與狀態**：依原因而定。`CoreDisabled` 施加 `ejectDamage` 鈍擊；`ForcedSeparation` 不施加傷害，改套後遺症 hediff。之後呼叫 `Notify_CapacityLevelsDirty` 和 `CheckForStateChange`（協助型駕駛員會在這裡倒地）。倒地者結束目前的 Job 並解除徵召。
6. **事件**：觸發 §2.8 的 `OnPilotEjected`，以及能力 worker 的 `Notify_GearedDown`。

- 既有的 `ExosuitDestory`（駕駛員進殘骸）改用這個流程搬運模塊，殘骸收容駕駛員的行為不變。
- 可脫離模塊（`CompSuitModule_Ejectable`）是「單一模塊脫落」，不是駕駛員彈出，不走這條路。

### 2.8 通用上下機事件

能力 worker 的鉤子只對掛了該能力的機體有效。給所有機體用的事件比照 `MechData` 既有的靜態事件寫法：

```csharp
public static class ExosuitEvents
{
    public static event Action<Pawn, Exosuit_Core, GearContext> OnGearedUp;
    public static event Action<Pawn, Exosuit_Core, GearContext> OnGearedDown;
    public static event Action<Pawn, EjectReason> OnPilotEjected;
    public static event Action<Exosuit_Core> OnFrameDisabled;
    public static event Action<Thing, Exosuit_Core> OnModuleWrecked;
}
```

- `GearContext`：龍門架、原地、協助登機、對接換核心、轉交無人機、強制分離。
- 模塊上的元件也可以實作 `IExosuitGearHandler`（比照既有的 `IExosuitDestructionHandler`），框架會逐一呼叫。
- **不寫 C# 的途徑**：`ExosuitExt` 新增 `thoughtOnGearUp`、`thoughtOnGearDown`、`hediffWhilePiloting`。§4 的「與機體融合」想法只要寫 XML 就能做出來。
- §7.3 的 `IModuleWreckHandler` 保留給模塊元件；靜態事件則給外部模組監聽。

---

## 3. 功能 A：隨時隨地上下機

**能力**：核心帶 `MF_Cap_FieldBoarding`。

**流程**

1. 駕駛員 Gizmo「原地下機」→ Job `WG_GetOffInField`：原地等待登機時間（§2.6，情境為「原地」，顯示進度條）。
2. 以駕駛員為中心生成 `MF_Building_FieldDock`。它是 `Building_MaintenanceBay` 的子類，**3×3**（與停機點相同，沿用 `bayRenderOffset`），**不可建造**，功能旗標見 §2.5（只有 `canAssistBoarding` 和 `isTemporary`）。
3. 呼叫既有的 `GearDown(pilot)`，模塊轉到 Dummy，駕駛員移到相鄰格。
4. 自動把這個停機點指派給該駕駛員（`CompAssignableToPawn_Parking`），讓既有的「上機」Gizmo 直接找得到它。
5. 重新上機時沿用既有的 `GetIn` 流程，`GearUp` 完成後 FieldDock 自行 `Destroy(Vanish)`。架上已空，`EjectAllModules` 不會掉出東西。

**落點**

- 需要 3×3 的空地。以駕駛員為中心搜尋半徑 3 以內第一個合法的 3×3 區域：每格都要可站立，而且沒有其他建築、門、床或藍圖。
- 下機 Gizmo 懸停時預覽落點；找不到落點時 Gizmo 改成 disabled 並說明原因，不讓玩家按下去才失敗。
- 區域內的物品沿用 `WipeMode.VanishOrMoveAside` 推開，其他 pawn 照常可以穿過。

**掩體（已決定：可以）**

- `passability = PassThroughOnly`，`fillPercent` 由核心 `ExosuitExt.fieldDockFillPercent` 決定（預設 0.5）。整塊 3×3 都提供掩護。
- 是否擋視線（`blockLight`）預設 false，避免遮住整個戰場。

**可被攻擊（已決定：可以）**

- `useHitPoints = true`，但建築本身不記 HP。`PreApplyDamage` 把傷害轉給 Dummy 身上的 `Exosuit_Core`，走同一套護甲模型（§8）和模塊傷害分配（§7）。玩家看到的結構值就是機體的結構值。
- 結構值歸零時依 §7.4 處理：核心癱瘓就變成可拖回的癱瘓機體，過量傷害就變成殘骸。
- 停在野外的機體可以被敵人當作目標，但優先度低於 pawn 和砲塔，避免吸走所有火力。

**可被奪取（已決定：可以）**

- 敵方 pawn 可以登上沒有人看守的 FieldDock：附近沒有我方 pawn，而且該 pawn 通過 `CanAcceptPawn` 的種族和體型檢查（派系條件放寬）。
- 新增 `JobGiver_StealParkedExosuit`，以 Harmony 插進突襲者的 ThinkTree，觸發機率與距離門檻做成設定。登機後機體歸對方派系，對方撤退時會開著它離開地圖。
- 反制手段（已決定：延長破解時間）：FieldDock 提供「上鎖」Gizmo。上鎖後敵方登機前要先破解，時間是一般登機時間乘上設定 `lockHackMultiplier`（§2.6）。破解期間有進度條，玩家看得到，也來得及反應。**不提供完全禁止奪取的選項。**
- 被奪走的機體在對方死亡或倒地後，走既有的屍體拆解或倒地處理流程（`FloatMenuOptionProvider_ExosuitDown`）。

**其他邊界**

- 其他殖民者能不能開走這台？允許，前提是通過 `CanAcceptPawn`，並把指派改成新駕駛員。
- 與「與機體共事」時段的互動：自動上機會找到被指派的 FieldDock；自動下機要不要優先原地下機，做成龍門架或駕駛員層級的開關。
- 打包並隨商隊帶走留到之後再做：`DeSpawn` 不會呼叫 `Destroy`，模塊會跟著建築存檔，要另外驗證。
- 核心同時帶 `Unmanned` 時，「原地下機」旁邊多一個「下機並交給 AI」：模塊移到無人機 pawn，而不是 FieldDock（見 §6.3）。
- 和 B 衝突時以 B 為準（永久鎖定的機體不顯示原地下機）。

---

## 4. 功能 B：上機後不能下機（永久鎖定）

**來源**：`ExosuitExt.CanGearOff=false`（舊欄位，直接生效）或核心能力 `MF_Cap_PermanentLink`。

**行為**

- 所有下機入口都經過 2.3 的判定而被擋下。
- **上機前確認**：龍門架 Gizmo 和右鍵選單在上永久機體前跳出 `Dialog_MessageBox`（「此機體上機後無法離開」）。
- **自動上機（「與機體共事」時段）不得選擇永久機體**，只能由玩家手動下令。
- 能離開機體的情況只剩：
  1. 機體被擊毀（既有的殘骸流程）。
  2. 駕駛員死亡（既有的屍體拆解流程 `FloatMenuOptionProvider_ExosuitDown`）。
  3. 強制分離（已決定採用，見下方）。
- **強制分離（只能在對接時進行）**：
  - 入口：龍門架有駕駛員對接時，Gizmo「強制分離」（需要確認視窗）會排入一筆待處理工作。
  - 執行者：由醫生執行（WorkType Doctor）。新 `JobDriver_ForceSeparateAtGantry` 在龍門架旁進行，工作量由能力參數 `separationWork` 決定。
  - 結果：成功時走 `GearDown`，模塊留在架上；駕駛員獲得手術後遺症 hediff `MF_SeparationTrauma`（嚴重度隨醫療技能降低）和想法 `MF_SeparatedFromFrame`。失敗時（機率由醫療技能和龍門架的工作速度決定）駕駛員受傷，下次需要重來。
  - 協助型駕駛員（核心同時帶 `MobilityAssist`）分離後會倒地，結束後自動排入救援，送上床。
  - 能力參數 `allowForcedSeparation`（預設 true）。內容模組可以關掉，做出「至死方休」的機體。
  - 數值（工作量、失敗率曲線、後遺症持續時間）先填暫定值，實測後再調整，全部做成能力參數，方便內容模組覆寫。
- **核心癱瘓時**（§7.4）：駕駛員不會被彈出，而是留在機體內並因 hediff `MF_FrameDisabled` 倒地。玩家把他搬回龍門架對接，對接後可以更換核心；換成非永久核心等同強制分離，條件與後果相同。
- **長期生活**：
  - 睡眠：已有 `WG_SleepInWalkerCore`。
  - 醫療、修理、裝彈：一律走對接（2.2）。
  - 倒地：右鍵選項改成「搬回龍門架對接」。
- 可選的內容層加成：「與機體融合」想法，依特性或意識形態給正面或負面心情。屬於內容模組的範圍，框架提供 §2.8 的通用事件和 XML 欄位（`thoughtOnGearUp` 等），不寫 C# 也能做。

---

## 5. 功能 C：龍門架協助登機（無法行動的殖民者）

**能力**：核心帶 `MF_Cap_MobilityAssist`（例如神經接駁或全包覆座艙）。**沒有這個能力的機體不能協助登機**，因為裝上去駕駛員仍然會倒地，沒有意義。

### 5.1 讓「不能動的人」穿上機體後能動

- 原版 hediff 救不了 Moving = 0 的情況（見 1.2），所以用 Harmony **postfix `PawnCapacityUtility.CalculateCapacityLevel`**：駕駛員穿著有此能力的機體時，`result = max(result, floor)`。
  - 參數：`<capacityFloors><Moving>0.6</Moving><Manipulation>0.5</Manipulation></capacityFloors>`。
  - 只允許 Moving、Manipulation 這類「機體能代勞」的能力；**Consciousness 不可設定**（ConfigErrors 擋掉），昏迷的人不能駕駛。
  - Moving > 0 之後 `ShouldBeDowned` 自然回傳 false，其他檢查 `CapableOf(Moving)` 的地方也會一致。移動速度已經由 `StatPart_MoveSpeed` 覆寫。
  - 上機、下機或能力變動時呼叫 `health.capacities.Notify_CapacityLevelsDirty()` 和 `health.CheckForStateChange(null, null)`。
- 疼痛休克：不必寫程式，模塊用 `equippedStatOffsets` 加 `PainShockThreshold` 就可以處理。
- 缺肢穿戴：`CanWearAllModules` 對有此能力的機體跳過 `HasPartsToWear`。`GearUp` 遇到缺肢的情況時，改走 Dummy 的 ThingOwner 直放加 `Lock`，不經 `Wear()`。種族限制（`PawnCanWear`）和生物編碼照常檢查。

### 5.2 龍門架流程

1. 龍門架指派駕駛員（沿用 `CompAssignableToPawn_Parking`；需要確認 `FreeColonists` 是否包含倒地的人）。
2. 龍門架 Gizmo「協助登機」開關；也可以直接下令「立即送上機」。
3. 新 `WorkGiver_CarryPilotToGantry`，同一個類別註冊成兩個 WorkGiverDef，**搬運（Hauling）和醫生（Doctor）都能接**（已決定）：
   - Hauling 版：一般優先度，平時由搬運者處理。
   - Doctor 版：放在原版救援（Rescue）附近的優先度，醫生會優先把需要的人送上機。
   - 另外在倒地殖民者的右鍵選單加上「送上龍門架登機」，用法同原版的「救援」，任何能搬運的 pawn 都可以直接下令執行。

   觸發條件：
   - 龍門架有機體（`HasGearCore`），而且機體預覽的能力含有 MobilityAssist。
   - 指派的駕駛員「需要協助」（`Downed` 或 `!CapableOf(Moving)`）、意識清醒（`CanBeAwake`）、可到達、不在精神崩潰中。
4. `JobDriver_CarryPilotToGantry`：預約龍門架和駕駛員 → 走到駕駛員身邊（也可能在醫療床上）→ `StartCarryThing` → 走到 InteractionCell → 等待登機時間 → 放下 → `GearUp` → 刷新能力並觸發 `CheckForStateChange` → 駕駛員起身。

### 5.3 邊界

- 協助型駕駛員下機會立刻倒在龍門架上：下機 Gizmo 要警告，自動下機預設跳過這種駕駛員，下機後交給原版救援流程送上床。
- MobilityAssist 掛在核心上（§2.1），所以失去這個能力的情況就是核心癱瘓，**以 §7.4 為準**：協助型駕駛員經 `EjectPilot`（§2.7）彈出後倒地，交給原版救援流程。核心同時帶 `PermanentLink` 時則不彈出，在機體內倒地，搬回龍門架對接。
- 少見的情況：子模組把 MobilityAssist 掛在非核心模塊上，而該模塊被彈出或完全損壞。這時駕駛員在機體內倒地，走既有的「搬回龍門架」流程（對接或下機）。

---

## 6. 功能 D：無人駕駛

**能力**：核心帶 `MF_Cap_Unmanned`（例如 AI 核心或遙控接收器）。龍門架提供「無人出擊」「召回」和「警戒時自動出擊」。

### 6.1 控制模型（已決定：D1+ 可徵召直控）

| 方案 | 說明 | 狀態 |
|------|------|------|
| D1 自律 + 指令 | 未徵召時執行自訂 ThinkTree：守備（龍門架周圍半徑）、護衛某殖民者、待命、返航 | **採用**（未徵召時的行為） |
| D1+ 可徵召直控 | 玩家可以徵召無人機，像殖民者一樣移動、指定攻擊目標、切換武器 | **採用** |
| D2 機械師頻寬 | Biotech 機械師控制，消耗頻寬 | 不做 |
| D3 遠端駕駛台 | 殖民者坐在控制台遙控 | 不做（之後再考慮） |

**可徵召直控的實作點**（spike 時逐項確認）：

- 讓無人機 pawn 擁有 `drafter`：原版只給玩家派系的人形和殖民地機械體建立，要 postfix `PawnComponentsUtility.AddAndRemoveDynamicComponents`，在無人機種族、玩家派系、已生成時補上。
- 「玩家可控制」的判定（`Pawn.IsPlayerControlled` 一類，位於 `Pawn.cs:858` 附近）在無人機上回傳 true，讓選取、Gizmo、右鍵選單的移動和攻擊指令都能用。
- 徵召 Gizmo、武器與砲塔 Gizmo 沿用既有的模塊武器 Gizmo；工作分頁不顯示（無人機不做工作）。
- 殖民者列（已決定）：**只在徵召時**與殖民者混排顯示；解除徵召後從殖民者列移除，改從龍門架的 Gizmo 或地圖上選取。實作上補殖民者列的 pawn 收集邏輯，並在徵召狀態改變時標記殖民者列需要重建。
- 解除徵召後回到 D1 的 ThinkTree 模式（守備、護衛、待命、返航）。

### 6.2 無人機 pawn

- 出擊時建立「無人機 pawn」，把龍門架 Dummy 身上的模塊整套移過去。返航對接後移回 Dummy，再丟棄無人機 pawn。部署期間無人機 pawn 是正常的地圖 pawn，模塊隨它存檔。
- **種族（已決定：非人形 ToolUser）**：新種族 `MF_ExosuitDrone`，`intelligence = ToolUser`，不從 Human 繼承。以下是已對照原版原始碼確認的行為：
  - `PawnComponentsUtility.CreateInitialComponents`：ToolUser 就會建立 `equipment` 和 `apparel`，可以穿模塊、拿模塊武器；技能、背景、訪客、工作設定、意識形態、風格、基因只有人形才建立，所以無人機天生不會碰到殖民者系統。
  - 自訂 `FleshTypeDef MF_DroneFrame`，`isOrganic = false`：`IsFlesh` 依 `FleshType.isOrganic` 判斷，所以不會建立社交關係；`IsMechanoid` 只看 FleshType 是否為原版 Mechanoid，所以也不會套用 Biotech 機械體的邏輯。
  - **要處理的坑**：
    - `AddAndRemoveDynamicComponents` 會給「智力 ≤ ToolUser、有派系、非機械體」的 pawn 建立 `training`（馴獸）追蹤器，要用 postfix 移除，並隱藏動物分頁。
    - 同一個方法只給玩家派系的人形或殖民地機械體建立 `drafter`，要用 postfix 補上（§6.1）。
  - 需求：`foodType = None`、`needsRest = false`；其餘 NeedDef 的條件要在 spike 時逐一確認。
  - 穿戴：模塊一律走 Dummy 的 ThingOwner 直放加 `Lock`，不經 `Wear()`（避開 `HasPartsToWear` 等檢查）。
  - 渲染：另建無人機專用的渲染樹（參考 `Dummy` 渲染樹）。要驗證非人形 pawn 的衣物渲染節點，以及框架的 `DynamicPawnRenderSetup_Apparel_Patch` 是否照常運作。
- 技能：非人形沒有技能追蹤器，射擊、近戰相關的屬性改由種族 `statBases` 加上能力參數給定，可以依 AI 核心的品質調整。spike 時要確認原版 `SkillNeed` 在 `skills == null` 時的回傳值，必要時補 StatPart。
- 能源與自動返航：見 §6.4。
- 核心癱瘓：模塊轉進癱瘓機體（§7.4），可以拖回，無人機 pawn 丟棄。過量傷害時走 `ExosuitDestory`，但殘骸**不**收容無人機 pawn（直接丟棄）。

### 6.3 與真人駕駛共存（已決定：不互斥）

帶 `Unmanned` 的機體可以無人出擊，也可以正常讓殖民者上機。

| 情境 | 行為 |
|------|------|
| 有人駕駛 | AI 當作輔助：套用能力參數 `pilotedStatOffsets`（例如瞄準、反應），砲塔模塊在駕駛員沒有下令時自動索敵 |
| 在龍門架上機 | 照常走 `GearUp`，龍門架的「無人出擊」Gizmo 在機體被開走時自然消失 |
| 殖民者登上已部署的無人機 | 對無人機右鍵「登機」：模塊從無人機 pawn 轉到殖民者身上（同 `GearUp` 的檢查），無人機 pawn 丟棄 |
| 野外下機 | 多一個「下機並交給 AI」選項：模塊轉到新的無人機 pawn，原地繼續守備，不生成 FieldDock |
| 駕駛員在機體內倒地（延伸目標） | AI 接管返航：駕駛員暫存進無人機 pawn 的內部容器（參考 `Building_EjectorBay.innerContainer`），由 AI 開回龍門架，對接後放出交給救援流程 |

### 6.4 母港、返航與警戒出擊

**母港**

- 出擊的那座龍門架就是母港，存在無人機的 comp 上（`homeGantry`，`Scribe_References`）。
- 出勤期間母港保留給這台無人機：檢視字串顯示「無人機出勤中」，不能放上其他機體，也不能指派其他駕駛員。
- 龍門架 Gizmo：「召回」「解除母港」（解除後龍門架恢復可用，無人機改找新母港）。無人機 Gizmo：「改設母港」（選擇另一座有 `canDeployUnmanned` 的空龍門架）。
- **母港失效**（被拆、被移除，或旗標不再允許）：改找最近一座有 `canDeployUnmanned` 的空龍門架，並設為新母港。找不到時原地待命，並發出「無可返航的龍門架」訊息。

**返航門檻**（設定提供預設值，每台無人機可以用 Gizmo 覆寫）

| 條件 | 預設 |
|------|------|
| 結構值低於 | 40% |
| 燃料低於（只有機體帶 `CompFuelCell` 時才檢查） | 20% |
| 所有武器模塊的彈藥都耗盡 | 開啟 |

- 只在**未徵召**時自動返航。徵召中達到門檻時只發出警告訊息，讓玩家自己決定。
- 返航流程：走到母港 → 模塊移回 Dummy → 無人機 pawn 丟棄 → 龍門架照常排入修理和裝彈。
- 龍門架開關「整備完成後自動再出擊」（預設關閉）。

**能源**

- `Unmanned` 的能力參數 `requiresFuel`（預設 false）。
  - 設成 true 時，機體必須帶有 `CompFuelCell` 的模塊才能出擊，否則「無人出擊」Gizmo 顯示「需要燃料電池」。
  - 設成 false 時，續航不受限制，只看結構值和彈藥門檻。

**警戒時自動出擊**

- 龍門架開關（預設關閉）：地圖上出現敵對威脅時，如果機體整備狀態達標（結構值和彈藥都高於返航門檻），就自動出擊並進入守備模式。
- 威脅解除並持續一段時間（設定，預設 2500 ticks）後自動返航。
- 這是 D1（未徵召）的行為；玩家徵召後完全由玩家控制，自動規則暫停，直到解除徵召。

### 6.5 其他待定

- CE：無人機的彈藥背包補給（P4 沒有另外做）。殖民者可以把彈藥交給無人機，它會自己裝填；龍門架不會補充 CE 彈匣。
- 駕駛員在機體內倒地後由 AI 接管返航（§6.3 的延伸目標）：**P4 沒有做**，`EjectReason.AITakeover` 仍保留。

---

## 7. 功能 E：模塊完全損壞

**目標**：模塊耐久歸零後進入「完全損壞」狀態，失去所有功能，**不能修理**，只能拆下並回收部分資源。

### 7.1 規則

- 設定 `enableModuleWreck`（預設開啟）。關閉時維持現行規則（每個模塊最低保留 1 HP）。
- `ApplyDamageToModules` 允許分配到 0，不再保留 1 HP；歸零的模塊標記 `wrecked`（存在 `CompSuitModule`，舊存檔預設 false）。
- **核心模塊歸零時，機體進入「癱瘓」**（已決定，見 §7.4），可以拖回龍門架。只有過量傷害才會直接擊毀。非核心模塊全部歸零時，只要核心還有結構值，機體仍然存活。
- 已損壞的模塊：
  - 不提供裝備加成：Harmony patch `StatWorker` 的裝備加成計算，跳過已損壞模塊；`RefreshCapacity` 不計它的載重。
  - **質量照算**：可能因此超載變慢，這是刻意設計的玩法後果。
  - 武器（`CompModuleWeapon` / `CompApparelForcedWeapon`）卸下並停用，砲塔（`CompTurretGun`）停火，能力（除了 `persistsWhenWrecked`）失效。
  - 仍然佔用槽位，必須先拆掉才能裝新的。
  - 不再分攤傷害；溢出的傷害轉給其他模塊。
- 可脫離模塊（`CompSuitModule_Ejectable`）維持在 1 HP 彈出，不會進入完全損壞（`DepletionFloor` 不變）。

### 7.2 拆除與回收

- 龍門架和自動修理臂的修理流程要**排除** `wrecked` 模塊（見 1.3）。
- ITab 的槽位顯示「完全損壞」，按鈕改成「拆除回收」，並預估產出（例如「鋼鐵 ×20、零件 ×1」）。這個操作沿用既有的待處理工作佇列（`RequestRemoveModule` → `JobDriver_RemoveModuleAtGantry`）。
- 拆除完成時**不**呼叫 `Conversion()` 轉成物品，改呼叫 `MechUtility.Salvage(module)`：依模塊物品形態的 `costList` 和 stuff 乘上回收比例，產出原料。
- **回收比例沿用原版建築拆除**（2026-12-18 改定，取代原本的工藝技能屬性）：
  - 比例 = 模塊物品形態 def 的 `resourcesFractionWhenDeconstructed`（原版欄位，預設 0.5），上限為成本的 100%，跟拆除建築一樣不受執行者技能影響。內容模組可以逐一模塊在 XML 調整。
  - 原地拆解（不經龍門架：癱瘓機體原地拆解、屍體或倒地者拆解、彈出、下機、龍門架被摧毀）再額外 ×0.5，等於原版建築被摧毀時的 25%。
  - 原地拆解癱瘓機體的人會獲得工藝經驗。
- 機體被擊毀時，殘骸裡已損壞的模塊同樣改成回收原料，比例 ×1.0（拆除殘骸本身就是一次拆除）。

### 7.3 給內容模組的鉤子

- `IModuleWreckHandler.OnModuleWrecked(Exosuit_Core core)`：例如損壞時爆炸或漏油起火。
- `IModuleWreckHandler.OnFrameDisabled(Exosuit_Core core)`：核心癱瘓時呼叫。
- `CompProperties_ExosuitModule.wreckedGraphicData`（可選）；沒填時用預設的暗色、焦黑效果加上火花或煙霧特效。

### 7.4 核心癱瘓與拖回（已決定）

**判定**

- 核心模塊 HP 歸零 → **癱瘓**（預設）。
- 以下情況改走既有的 `ExosuitDestory`（爆炸並留下殘骸）：
  - 讓核心歸零的那一擊溢出傷害 ≥ 核心 MaxHP × `overkillThreshold`（設定，**預設 50%，已決定**）。
  - 整機結構值（所有模塊）同時歸零。
- 設定「核心歸零時」：癱瘓（預設）或直接擊毀（舊行為）。

**癱瘓後的處理（依駕駛者分流）**

| 駕駛者 | 處理 |
|--------|------|
| 一般駕駛員 | 經 `EjectPilot`（§2.7，原因 `CoreDisabled`）彈到相鄰格，可選的鈍擊傷害 `ejectDamage`；機體轉成「癱瘓機體」物品 |
| 協助型駕駛員（MobilityAssist） | 同上，彈出後倒地，交給原版救援流程 |
| 永久鎖定駕駛員 | **不彈出**：留在機體內並因 hediff `MF_FrameDisabled`（Moving `setMax 0`）倒地。用既有的「搬回龍門架」改走對接（§4） |
| 無人機 | 無人機 pawn 丟棄，模塊轉成癱瘓機體 |
| 停在野外的 FieldDock | FieldDock 移除，架上模塊轉成癱瘓機體 |

**癱瘓機體 `MF_DisabledFrame`**

- 可搬運的物品（`ThingWithComps` + `IThingHolder`），內含全部模塊（包括已損壞的核心），寫法參考 `Building_Wreckage.moduleContainer`。
- 顯示總質量；圖像預設用通用的癱瘓機體貼圖，核心可以用 `ExosuitExt.disabledFrameGraphic` 覆寫。
- 搬運手感（已決定）：照原版單人搬運，**不**依質量降低搬運者的速度。
- 可被攻擊；被摧毀時內含模塊全部以殘骸比例回收。
- 不會自行腐壞。不放進任何倉儲分類，所以不會被一般搬運丟進倉庫，只由專用 WorkGiver 搬運；實作時要確認原版的倉儲判定確實這樣運作。

**拖回**

- `WorkGiver_HaulDisabledFrame`（Hauling）：把癱瘓機體送到最近一座有 `acceptsDisabledFrame`（§2.5）的空龍門架。內建龍門架中只有整備龍門架符合。
- 右鍵癱瘓機體：「拖回龍門架」（直接下令），或「原地拆解回收」（回收 ×0.5）。
- 送達後，內容物以 `TryPutOnDummy` 放上 Dummy，龍門架顯示「核心完全損壞」。玩家可以選擇：
  - 更換核心並保留其他模塊（沿用 `keepModulesOnCoreReplace`）：舊核心自動拆除並回收。
  - 全部拆除：損壞的模塊回收原料，完好的模塊轉回物品。
- 沒有可用的龍門架時，WorkGiver 不產生工作，右鍵選項顯示原因。

### 7.5 敵方癱瘓機體的鹵獲

**問題**：護甲規則雙方對稱（§8.3），敵方機體核心歸零時同樣會留下癱瘓機體。如果不加限制，玩家把它拖回龍門架、換上一顆核心，就能拿到幾乎完整的整套模塊。現行規則只能拆解倒地者或屍體，而且模塊會隨機損失，兩者落差太大。

**規則**（設定 `enemyFrameCapture`，預設值待決定，見 §12.3）

| 模式 | 行為 |
|------|------|
| 禁止 | 敵方癱瘓機體只能「原地拆解回收」（×0.5，§7.2），不能拖回 |
| 需破解（建議預設） | 可以拖回；送達後龍門架標示「敵方鎖定」，必須完成「破解」才能使用或拆下模塊 |
| 直接可用 | 和我方癱瘓機體相同 |

**需破解模式**

- 破解是龍門架上的待處理工作。WorkType 用 Crafting，技能看工藝；工作量依內含模塊的總市值計算。
- 完成時每個未損壞的模塊各自擲一次「自毀」：機率由設定 `captureSelfDestructChance` 決定（預設 25%），失敗的模塊直接變成完全損壞，只能回收原料。這和現行拆解的隨機損失手感一致。
- 破解完成前：模塊不能裝也不能拆；龍門架不能出擊或登機；整台機體只能放棄或改成原地拆解。
- 破解完成後，龍門架改歸我方派系，接著走 §7.4 的「更換核心」或「全部拆除」。

**其他**

- 敵方駕駛員經 `EjectPilot` 彈出後是一般的敵方 pawn，照原版可以俘虜。
- 拖回戰場上的敵方殘骸不算偷竊，不影響派系好感。
- 敵方癱瘓機體預設禁止搬運（同原版對敵方物品的處理），玩家要先「解除禁止」才會產生搬運工作，避免殖民者在戰鬥中衝出去撿。

---

## 8. 功能 F：結構值護甲的原版戰鬥平衡（Mod 設定）

### 8.1 現況問題

依 [Exosuit_Core.cs:70](../Thing/Exosuit_Core.cs#L70)–[:129](../Thing/Exosuit_Core.cs#L129)：

1. `CheckPreAbsorbDamage` 一律回傳 true（完全吸收）。只有結構值低於 `ArmorBreakdownThreshold`（預設 25%）時，每次命中才有 25% 機率打到駕駛員。
2. 護甲沿用原版公式（以機體為 `armorThing=null` 呼叫，機體本身不磨損）。差值 m = 護甲 − 穿甲：

   | 例子（示意數字） | m | 無傷 | 減半 | 全傷 | 期望結構傷害 |
   |---|---|---|---|---|---|
   | 護甲 1.6 vs 穿甲 0.2 | 1.4 | 70% | 30% | 0% | 15% |
   | 護甲 2.2 vs 穿甲 0.2 | 2.0 | 100% | 0% | 0% | **0%** |

   框架另外的「穿甲 ×2 > 護甲時 25% 機率護甲減半」只對高穿甲武器有效。
3. 結論：一般火力下機體幾乎不掉血，駕駛員則在 75% 結構值以前完全無傷。

### 8.2 設定項（僅原版戰鬥；CE 啟用時這一頁停用並說明）

| 設定 | 範圍 | 預設（均衡） | 作用 |
|------|------|------|------|
| 護甲模式 | 框架原始 / 均衡 | **均衡**（已決定預設開啟） | 「原始」= 現行行為，給想維持舊手感的玩家 |
| 護甲有效係數 | 0.5–1.0 | 0.8 | 計算前先乘到機體護甲上 |
| 完全偏轉上限 | 0–100% | 50% | P(無傷) 的上限，避免高護甲變成無敵 |
| 最低結構損耗 | 0–30% | 10% | 就算被偏轉，結構值仍至少扣原始傷害的 X%（磨損） |
| 駕駛員穿透曲線 | 最大機率 0–60% | 35% | 取代固定的「低於 25% 時 25% 機率」：穿透率隨結構值百分比線性上升（滿血 0%，歸零時達到最大值） |
| 衝擊傳導 | 0–30% | 10% | 鈍擊、爆炸類傷害護甲後，有一部分以 Blunt 傳給駕駛員 |
| 結構值倍率 | 0.5–2.0 | 1.0 | 乘在模塊 MaxHP 上 |

### 8.3 實作要點

- 把計算抽成 `ExosuitArmorModel`（原始和均衡兩種策略），`Exosuit_Core.GetPostArmorDamage` 保持 `virtual`，覆寫它的內容模組不受影響。
- 衝擊傳導：`CheckPreAbsorbDamage` 只能整筆吸收或整筆放行，不能改傷害量。做法是吸收後另外對駕駛員 `TakeDamage(new DamageInfo(Blunt, x))`，並加上 `[ThreadStatic]` 防重入旗標，避免這筆傷害再進一次機體吸收。
- 結構值倍率：`CompSuitModule.maxhp` 有快取，設定變更時要清掉快取並重算 `Exosuit_Core`。變更前後的 HP 比例要保持不變，避免改設定時直接扣血或補血。
- 設定頁附預覽表：列出常見的「護甲 / 穿甲」組合，在兩種模式下的無傷、減半、全傷機率和期望傷害，方便調整數值。開發模式另加 Debug action，模擬 N 次命中並統計。
- 敵方 NPC 的機體套用同一套規則（雙方對稱）。
- 預設開啟代表現有玩家更新後機體會明顯變脆。changelog 和設定頁頂端都要說明，並提供「一鍵回到框架原始」按鈕。
- 和 E 的關係：F 讓傷害真的打得進來，E 讓打進來的傷害有後果。兩者建議同一階段上線。

---

## 9. 分期與驗收

| 階段 | 內容 | 依賴 | 驗收標準 |
|------|------|------|----------|
| **P0 基礎** | 能力系統骨架、`ExosuitSettings`、下機統一入口、對接模式（修理、裝彈、治療、手術）、龍門架功能旗標、統一登機時間、`EjectPilot`、通用事件、§1.3 順手修 | — | 舊存檔讀取無紅字；對接後不下機就能修理、裝彈、被治療和動手術；只填 `canRepair` 的子模組龍門架自動推導出新旗標；龍門架上下機時間與現行公式完全相同 |
| **P1 戰損** | F 護甲平衡設定（預設均衡）+ E 模塊完全損壞 + 核心癱瘓與拖回 + 拆除回收 + §7.5 敵方鹵獲 | P0 的 Settings、`EjectPilot`（可以和對接並行開發） | 設定切換後立即生效；預覽表數字和實測一致；模塊歸零後失去功能、不能修理、拆除產出原料（比例同原版建築拆除）；核心歸零時變成可拖回的癱瘓機體，過量傷害時才變成殘骸；敵方癱瘓機體依鹵獲模式處理 |
| **P2 上下機** | A 隨地上下機（3×3、掩體、可被攻擊）、B 永久鎖定（上機確認、對接時強制分離）、§2.2.1 對接時更換非核心模塊；A 的敵方奪取可以排在 P2 後段 | P0、P1（FieldDock 受傷沿用戰損） | 野外下機和再上機的模塊完整（數量、HP、彈藥、燃料都不變）；FieldDock 受到攻擊時扣的是機體結構值；永久機體的所有下機入口都被擋下，只有對接時的強制分離能讓駕駛員離開；對接時換武器模塊後武器正確切換 |
| **P3 協助登機** | C（搬運和醫生兩種 WorkGiver、右鍵「送上龍門架登機」） | P0、P2 的下機入口 | 雙腿截肢的殖民者被搬運者或醫生送上機後起身並能行走；下機後倒地並被送上床 |
| **P4 無人駕駛** | 先 spike（非人形 ToolUser 種族的穿戴、渲染、需求、技能屬性、移除馴獸追蹤器、drafter、玩家控制判定、殖民者列，1–2 天），再做 D1+、§6.3 的共存行為和 §6.4 的母港、返航與警戒出擊 | P0、P1 | 無人機沒有心情、社交、工作分頁和馴獸分頁；母港失效時改找新母港；未徵召時達到門檻會自動返航；警戒出擊在威脅解除後返航；只在徵召時出現在殖民者列；可徵召並直接操作無人機；解除徵召後執行守備或返航；出擊、交戰、返航對接、補給、召回的循環可以運作；殖民者能登上無人機，也能在野外下機交給 AI；讀存檔不遺失模塊 |

### 9.1 P0 實作紀錄（2026-12-18）

已完成 §2.1–§2.8 與 §1.3。實作和上文的差異：

- `CanGearOff` 改成擴充方法 `pawn.CanGearOff()`，回傳 `AcceptanceReport`（不用 `out string`）。舊欄位 `ExosuitExt.CanGearOff = false` 在重建能力集合時自動換成 `MF_Cap_PermanentLink`，所以判定只走 worker。
- `EjectPilot(pilot, reason, Action<Apparel> moduleDestination = null, EjectOptions options = null)` 回傳 `bool`。模塊去向改用委派（不傳 `IThingHolder`），預設轉成物品放在駕駛員腳邊；能力可以用 `AllowsEject` 擋下（永久鎖定只放行強制分離和擊毀）。
- `CapabilityWorker` 多了 `AllowsEject`、`BoardingTimeFactor`、`BoardingConfirmationText`、`AllowsAutoBoarding`；`Notify_GearedUp/Down` 改傳 `CapabilitySet`。
- 對接不預約龍門架，改由 `IsOccupied`（架上有核心或有人對接）擋住其他人；麻醉倒地時仍視為對接中，手術才不會中斷。
- 新增 `BayExtension.boardingTimeFactor`；沒填時沿用舊公式 `base + base × (1 − 工作速度)`，結果逐 tick 相同。
- 追加：受傷自動對接。原版的病人工作（緊急治療、治療、休養）和倒地爬行都經過 `JobGiver_PatientGoToBed`，穿著機體時找不到床而回傳 null；postfix 改成去可治療的龍門架對接（`DockedTreatmentUtility.TryMakeTreatmentDockJob`、`Building_MaintenanceBay.FindTreatmentBayFor`）。只在需要包紮或有該做的手術時觸發，已包紮只需休養的傷不觸發，避免離開後又回來。龍門架優先順序：指派給自己的、沒有指派的、指派給別人的。倒地的駕駛員不會自己爬過去，仍要靠別人搬（屬 §5 協助登機）。設定頁可關閉（`autoDockForTreatment`，預設開）。

驗證（1.7 headless，PowerLoader 當內容模組；1.6 只確認可以編譯）：旗標推導、登機時間對照舊公式、對接後的修理（HP 0 的模塊不修）、治療與手術判定、存讀檔後仍在對接、永久鎖定的各入口、強制分離、擊毀進殘骸、實際跑登機、對接、自動解除對接、下機工作，以及用改動前的 DLL 建立的存檔（含進行中的登機工作）讀取無紅字。受傷自動對接另跑了一組：AI 自己走去對接、被醫生包紮、自動離開且不再回來，以及指派優先順序、設定開關、未穿機體的病人不受影響。


### 9.2 P1 實作紀錄（2026-12-18）

已完成 §7（E）、§8（F）與 §7.5。實作和上文的差異：

- **護甲**：`ExosuitArmorModel` 集中計算兩種模式的機率（`ArmorOdds`：不扣、減半、全額），設定頁的預覽表和實際判定共用同一套公式；`GetPostArmorDamage` 仍是 virtual。CE 啟用時均衡模式不作用，設定頁顯示說明並停用相關控制項。除錯選單有「Simulate armor model (1000 hits)」，會在 log 列出兩種模式的期望值與實測值。
- **改版提醒**：均衡模式是預設值，機體會比舊版脆。更新說明要寫清楚，並指出設定頁可以一鍵回到框架原始模式。
- **結構值倍率**：模塊存下 `wc_hpMult`（存檔時的倍率），讀檔時倍率不同就按比例換算目前 HP；改設定後已穿戴的模塊也會立即換算（`ExosuitSettings.ApplyRuntimeChanges`）。物品和穿戴形態互轉時保留 HP 比例。
- **完全損壞的模塊沒有物品形態**：任何讓它離開機體的路徑都直接拆成原料。龍門架拆除 ×1；下機、彈出、龍門架被摧毀、原地拆解 ×0.5；殘骸 ×1。`MechData` 仍會帶著 `wrecked` 旗標，作為保險。
- **回收比例**：原計畫的 `MF_ModuleSalvageYield` 屬性和設定頁的回收比例滑桿都移除，改用原版 `resourcesFractionWhenDeconstructed`（見 §7.2）。
- **加成歸零**：`StatWorker.StatOffsetFromGear` 的 postfix 只把完全損壞模塊的**正向**加成歸零，負向懲罰（例如移動減速）照算。
- **公開方法**：`RemoveModules`、`CompleteRemoveModule`、`DissambleFrom` 的簽名和 P0 相同，已編譯的內容模組不受影響。新 API：`IModuleWreckHandler`、`ExosuitEvents.OnModuleWrecked` / `OnFrameDisabled`、`MechUtility.Salvage` / `ConvertOrSalvage` / `SalvageEstimate`、`Exosuit_Core.DisableFrame()`（virtual）。
- **癱瘓機體**：`DisabledFrame` 是不能被一般搬運拾取的物品（`EverHaulable` 為 false），只走專用的 WorkGiver「拖回龍門架」（Hauling）。我方的機體可自動拖回；敵方的生成時預設禁用，玩家解除禁用後才會被搬，鹵獲模式為「禁止」時不能搬。被摧毀時所有模塊回收原料。
- **鹵獲破解**：需破解模式下，敵方機體送上龍門架後鎖住，鎖住期間不能拆裝模塊、不能登機、不修理不裝彈。破解是 Crafting 工作，工作量依模塊總市值計算（2,000–30,000），速度看工藝等級。完成時每個完好模塊依設定機率自毀（變成完全損壞）。龍門架提供「放棄鹵獲」（把機體放回地上）和「全部拆除」的 Gizmo。
- **永久鎖定的駕駛員**：核心歸零時不彈出，加上 `MF_FrameDisabled` hediff 倒地；要等 P2 的對接強制分離才能救出（目前可以由 `EjectPilot(ForcedSeparation)` 救出，hediff 會移除）。
- **未做**：§7.3 的 `wreckedGraphicData` 與暗色、焦黑渲染；§7.4 的 `ExosuitExt.disabledFrameGraphic`。癱瘓機體暫用原版機械殘骸貼圖，完全損壞只有標籤、檢視字串和損壞當下的火花煙霧。
- **建置**：`Exosuit.csproj` 的兩個目標框架原本共用同一個 obj 資料夾，會讓 1.6 的 DLL 被 net10 的版本蓋掉；已改成依目標框架分開（和 CE 專案相同）。

驗證（1.7 headless）：P1 專用測試 95 項全數通過，涵蓋設定預設值、兩種護甲模式的實測傷害和預覽公式一致、駕駛員穿透與衝擊傳導、結構值倍率換算（含以 1.5 倍存檔、讀檔後比例不變）、模塊完全損壞後武器卸下、加成歸零、質量照算、不修理、拆除回收量、核心歸零彈出並生成癱瘓機體、拖回龍門架後拆除（完好模塊轉回物品）、過量傷害變殘骸、永久駕駛員倒地後強制分離、敵方機體三種鹵獲模式、破解工作與自毀、放棄鹵獲、原地拆解，以及癱瘓機體、禁用狀態、鹵獲鎖定和破解進度的存讀檔。P0 的回歸測試（71 項）與受傷自動對接測試（18 項）重跑後全數通過。

### 9.3 P2 實作紀錄（2026-12-18）

已完成 §3（A）、§4（B）與 §2.2.1。實作和上文的差異：

**A：隨地上下機**

- 停機體 `MF_Building_FieldDock`（`Building_FieldDock`）不能建造，不畫地面設施，只顯示機體；模塊直接移到停機體上，不經過物品形態。拆除停機體會把模塊掉成物品，當作沒有人能駕駛時的退路。
- **攻擊目標**：停機體是 `IAttackTarget`，但不算「活動中的威脅」，不會讓襲擊或戰鬥狀態無法結束。原版近戰和還不能射擊的敵人只挑最近的目標，`TargetPriorityFactor` 壓不住，所以改成：敵人 30 格內還有其他可攻擊的人或砲塔時，停機體不會被選為目標。動物不會主動攻擊它。
- **掩體**：`CoverUtility.BaseBlockChance(Thing)` 的 postfix 讀取核心的 `fieldDockFillPercent`。CE 有自己的掩體計算，這個數值在 CE 下不作用。
- **奪取**：`JobGiver_StealParkedExosuit` 用 XML patch 插在 `AssaultColony` 的 `JobGiver_AIFightEnemies` 之前，沒有用 Harmony。我方有能行動的人在 8 格內就算有人看守，敵人會放棄並回去交戰；破解進度留在停機體上，換人也會接著做。每個敵人對每台機體只判定一次機率。
- 「上機」按鈕優先找停機體，再找指派的龍門架。
- **未做**：「與機體共事」時段結束時優先原地下機的開關；打包隨商隊帶走；「下機並交給 AI」（屬於 P4）。

**B：永久鎖定**

- 能力參數類別是 `CapabilityProps_PermanentLink`。暫定值：工作量 3,000；失敗率依醫療等級 0／8／20 為 50%／15%／2%，再受龍門架工作速度影響；失敗傷害 6–14；後遺症嚴重度依醫療等級為 0.9／0.6／0.3，每天恢復 0.15；心情 −6，持續 6 天。
- 強制分離成功時模塊留在架上；失敗時駕駛員受傷，需要重新下令。失敗的傷害直接作用在駕駛員身上，不扣機體結構值。
- `allowForcedSeparation = false` 時，上機確認改用「無法強制分離」的說明，按鈕顯示原因並停用。
- 被困在癱瘓機體裡的駕駛員，可以由同伴搬上龍門架對接後分離；選龍門架時會跳過不能分離的種類。

**§2.2.1：對接時更換模塊**

- 沿用原本的工作佇列和機體分頁，對接時分頁顯示的是駕駛員身上的模塊。
- **對接時更換核心**：改成直接擋下並提示，不自動接強制分離再封入。要換核心就先分離、在架上換好，再重新上機。
- 模塊在安裝完成前一直是物品，所以中斷時不會遺失。駕駛員離開對接時，針對他的待處理工作全部取消。
- 正在組裝機體的空龍門架不能對接。
- 玩家下令對接後，就算沒有事做也會先等 2,500 tick 再自動離開，留時間安排換模塊；自動對接治療不受影響。

**順手修（P1 的遺漏）**：整台機體的結構值一次歸零時（例如只剩核心、其他模塊已全毀），原本會跳過「癱瘓」和「過量傷害」的判斷，一律變成殘骸。現在和只有核心歸零時用同一套規則。

驗證（1.7 headless）：P2 專用測試 143 項，清除地圖上隨機生成的敵對生物後連續五輪全數通過。涵蓋：野外下機和再登機的模塊（同一批物件、數量、HP、燃料）、落點不足時停用、登機時間倍率、掩護值、傷害只扣結構值、停放時模塊全毀、癱瘓與殘骸、永久機體的每個下機入口、強制分離的成功與失敗、被困駕駛員的救援、死亡後拆解、對接換武器模塊、中斷取消、敵人奪取、上鎖與破解、看守，以及停機體、分離進度和換到一半的模塊存讀檔。P1（95 項）、P0（71 項）與自動對接（18 項）重跑後全數通過。

**沒有測到**：機體分頁、落點預覽、設定頁和停機體的實際畫面（headless 看不到）；1.6 只確認能編譯；彈藥（測試用的 PowerLoader 沒有帶彈藥的模塊，只驗證了模塊是同一批物件）；CE 環境；多人遊戲。

### 9.4 P3 實作紀錄（2026-12-18）

已完成 §5（C）。內容模組只要在核心的 `CompProperties_ExosuitModule` 加上：

```xml
<capabilities>
  <li Class="Exosuit.CapabilityProps_MobilityAssist">
    <def>MF_Cap_MobilityAssist</def>
    <!-- 以下可省略，這些就是預設值 -->
    <capacityFloors>
      <Moving>0.6</Moving>
      <Manipulation>0.5</Manipulation>
    </capacityFloors>
    <assistedBoardingFactor>1.5</assistedBoardingFactor>
  </li>
</capabilities>
```

實作和上文的差異：

- **缺肢穿戴**：沒有繞過 `Wear()` 直接放進 ThingOwner，而是只在上機的那一刻，對這位駕駛員的模塊放寬 `ApparelUtility.HasPartsToWear`。`Wear()` 照常執行，HAR 的種族限制和其他模組的補丁都保留。
- **能力下限的範圍**：只能設定「昏迷時歸零」的能力（移動、操作等）。意識、呼吸這類會在 ConfigErrors 報錯，執行時也會忽略。Moving 下限必須高於 0.15，否則駕駛員站不起來。交易估價不計入機體的幫助。
- **協助登機開關預設關閉**。站著的駕駛員下機後倒地時會自動關掉，免得馬上又被送回去；原本就倒地的人下機則維持開啟。
- **自動搬運會等駕駛員養好傷**：需要包紮、等待手術、傷口癒合中或疾病未免疫時都先不送。慢性病（例如腫瘤、氣喘）只在需要治療的那段時間擋住，包紮後就會去接。玩家直接下令不受這個限制。
- **昏迷或疼痛休克的人一律拒絕**，因為裝上去仍然會倒地。模塊提供的 `PainShockThreshold` 會計入。
- **永久鎖定的機體**：要玩家對這一位駕駛員明確確認，換人要重新確認，而且確認只用一次。強制分離之後不會又被自動封回去。
- 登機時間看搬運者的 `MF_PilotBoardingSpeed`，不看駕駛員的。附近 25 格有敵人時不會自動去搬。
- 停機體（§3）也能協助登機。
- 強制分離後倒地的駕駛員，由同一位醫生接著送上床。
- Doctor 版的優先度是 62，略高於原版救援的 60；Hauling 版是 95。

**順手修**：原版在駕駛員失去肢體時，會移除靠那個部位穿戴的服裝，所以斷臂會讓手臂模塊直接消失。現在穿著機體時模塊不受影響，對所有機體都有效，不限於有行動輔助的。

驗證（1.7 headless）：P3 專用測試 98 項，最終版連續兩輪全數通過。涵蓋：雙腿截肢者分別由搬運者和醫生送上機、起身行走、移動速度等於機體速度、下機後倒地並被救援上床、登機時間倍率、拒絕條件、慢性病、右鍵選單、立即送上機、搬運中斷、永久鎖定的確認與強制分離、核心癱瘓與殘骸、停機體、缺肢換模塊，以及搬到一半的存讀檔。P1（95 項）、P0（71 項）與自動對接（18 項）重跑通過。P2（143 項）重跑 12 輪，其中 1 輪有 1 項失敗（「襲擊者攻擊無人看守的停機體」，2,500 tick 內沒有造成傷害），之後 11 輪沒有重現，**成因未查明**。

**沒有測到**：按鈕、確認視窗和檢視面板的實際畫面（headless 看不到）；1.6 只確認能編譯；CE 環境；多人遊戲；真正的 HAR 種族（只用同一個方法上的模擬補丁驗證）；殖民地機械體擔任搬運者。

---

### 9.5 P4 實作紀錄（2026-12-19）

已完成 §6（D）。內容模組只要在核心的 `CompProperties_ExosuitModule` 加上：

```xml
<capabilities>
  <li Class="Exosuit.CapabilityProps_Unmanned">
    <def>MF_Cap_Unmanned</def>
    <requiresFuel>false</requiresFuel>          <!-- true：要有燃料電池模塊才能出擊 -->
    <boardingTimeFactor>2</boardingTimeFactor>  <!-- 登上無人機的時間倍率；機體有隨地上下機時用那邊的倍率 -->
    <statOffsets><ShootingAccuracyPawn>4</ShootingAccuracyPawn></statOffsets>              <!-- 無人機 -->
    <pilotedStatOffsets><ShootingAccuracyPawn>2</ShootingAccuracyPawn></pilotedStatOffsets> <!-- 有人駕駛時的輔助 -->
    <scaleWithQuality>true</scaleWithQuality>   <!-- 兩組加成依核心品質縮放 -->
  </li>
</capabilities>
```

「下機並交給 AI」另外需要 `MF_Cap_FieldBoarding`，而且機體不能是永久鎖定。目前帶這項能力的核心：`_KaiShek Logistic` 的復仇者步行框架（預設參數）。

**主要檔案**

| 檔案 | 內容 |
|------|------|
| `1.6/Defs/UnmannedDefs.xml` | 能力、種族、PawnKind、渲染樹、思考樹、工作 |
| `1.6/CE/Patches/UnmannedDrone.xml` | CE 的體型、命中體積（與成年駕駛員相同）、近戰工具、攜帶量、裝備分頁、射擊模式按鈕、交付彈藥；彈匣與換彈按鈕另由 `.source/CE/CEPatches_Drone.cs` 補上 |
| `Utils/DroneUtility.cs` | 生成與丟棄、搬移模塊、返航與彈藥判定、母港、登機、交給 AI |
| `Comp/CompExosuitDrone.cs` | 任務、母港、每 60 tick 的返航判定、Gizmo、存檔 |
| `Thing/Building_MaintenanceBay.Unmanned.cs` | 出擊、保留、接收、警戒與自動再出擊 |
| `Job/DroneJobs.cs` | 思考樹節點、返航、登機、交給 AI |
| `HarmonyPatches/Patch_ExosuitDrone.cs` | 徵召、殖民者列、右鍵選單、不能離開地圖、死亡轉癱瘓、渲染 |

**和原計畫不同或補上的細節**

- 「可由玩家控制」借用 `Pawn.IsColonySubhumanPlayerControlled`，不改 `IsColonist`，所以無人機不會出現在心情、工作、時間表等清單。殖民者列只在重算時附加徵召中的無人機。
- 穿戴物的武器按鈕（`CompApparelVerbOwner.CreateVerbTargetCommand`，火箭莢艙、導彈等模塊）只接受殖民者，用 transpiler 只在這一處放行無人機，不改 `IsColonistPlayerControlled`，否則駕駛員專用的按鈕也會出現。無人機另外補上 `Pawn_AbilityTracker`，模塊附帶的能力才會顯示。
- 模塊的渲染節點預設「僅限人形」，`PawnRenderTree.ShouldAddNodeToTree` 對無人機放行，否則整台機體不會顯示。
- 無人機沒有生命：任何致死效果或倒地都等於核心癱瘓，留下可以拖回的機體。穿透到駕駛員、衝擊傳導對無人機無效。
- 戰鬥紀錄或故事還提到的無人機不立即丟棄，交給原版的世界角色清理。
- 「整備後再出擊」只用在因結構、燃料、彈藥返航的機體，玩家召回的不會再出擊；機體被開走就取消。有殖民者正要登機時，警戒出擊會等。
- 返航設定會存回龍門架，下次出擊沿用。
- 彈藥判定包含武器架上的武器；有不消耗彈藥的遠程武器時不算打空。CE 透過 `DroneUtility.AmmoCheckers` 接上彈匣、身上備彈與彈藥背包，三者都沒有才算打空。
- 無人機不能加入遠行隊或離開地圖，所以「交給 AI」只能在自己的殖民地地圖使用。

**驗證（1.7 headless）**：P4 專用測試在原版 99 項、加上內容模組 107 項、再加上 CE 107 項，全數通過。涵蓋出擊與召回、徵召直控與殖民者列、守備、護衛、待命、各返航條件、自動再出擊、換母港、沒有母港、登機、交給 AI、燃料限制、近戰與射擊、警戒出擊、癱瘓與擊毀、屬性加成、武器架，以及存讀檔；並比對同一套機體穿在駕駛員和無人機身上時，四個方向每個圖層的位置一致。P3（98 項）、P2（143 項）、P0（71 項）、自動對接（18 項）、復仇者（49 項）重跑通過。P1（95 項）的「衝擊傳導」測試原本只打一發，約有一成會落空；拿掉無人機補丁對照後命中率相同（約 87%），確認是測試寫法造成，改寫後通過。

**沒有測到**：實際畫面（按鈕、視窗、貼圖）；1.6 只確認能編譯；多人遊戲。

---

## 10. 相容性

- **存檔**：新欄位（`wrecked`、`DockedPilot`、FieldDock、無人機 pawn）都要有預設值；需要改名時沿用 `BackCompat_Exosuit_1_6` 的作法。
- **1.6 / 1.7**：新 Harmony 補丁要同時在 net472 和 net10 兩個目標上驗證（Harmony 3 對 `__instance` 型別比較嚴格）。
- **CE**：F 只作用於原版戰鬥；E 的回收和 C 的能力下限與 CE 無關，但 CE 的 `CompAmmoBackpack` 要確認完全損壞時會正確停用。
- **多人遊戲**：新 Gizmo 一律用既有的 `[SyncMethod]` 包裝；設定值需要所有玩家一致。
- **HAR**：協助登機只略過缺肢檢查，種族限制照常檢查。

## 11. 測試

沿用 headless quicktest 加上一個一次性的 GameComponent，自行判定並輸出 PASS/FAIL，不碰共用的 Player.log。每個場景都包含一次存讀檔：

1. 對接：修理、裝彈、治療，然後存讀檔。
2. 原地下機 → 存讀檔 → 原地上機：模塊數量、HP、彈藥、燃料不變；找不到 3×3 落點時 Gizmo 為 disabled。
3. FieldDock 受到攻擊：扣的是機體結構值；核心歸零時轉成癱瘓機體；敵方 pawn 在無人看守時登機並開走；上鎖後破解時間依倍率延長，且有進度條。
4. 永久機體：逐一呼叫每個下機入口，全部失敗；對接後強制分離成功和失敗兩條路徑都正確；駕駛員死亡後拆解正常。
5. 雙腿截肢殖民者 → 分別由搬運者和醫生協助登機 → 不倒地、MoveSpeed 等於機體速度 → 下機後倒地。
6. 模塊完全損壞：功能失效、修理跳過；拆除產出等於成本 × 原版拆除比例，原地拆解再減半。
7. 核心癱瘓：一般駕駛員被彈出、永久駕駛員留在機體內倒地；癱瘓機體被拖回龍門架後更換核心，其他模塊保留；過量傷害時改成殘骸。
8. 護甲模式：固定隨機種子打 1000 次，期望傷害和預覽表一致；均衡模式是預設值。
9. 無人機：出擊 → 徵召操作（出現在殖民者列）→ 解除徵召後守備（從殖民者列消失）→ 返航 → 存讀檔 → 召回，模塊回到 Dummy；殖民者登上無人機；野外下機交給 AI；無人機身上沒有 `training`、`relations`、`skills`。
10. 母港與返航：拆掉母港後改找新母港；結構值降到 40% 時自動返航（徵召中只警告）；`requiresFuel` 時沒有燃料電池就無法出擊；警戒出擊在威脅解除後返航。
11. 龍門架旗標：只填 `canRepair` 的子模組龍門架推導出的新旗標正確；停機點拒絕收容癱瘓機體、拒絕無人出擊。
12. 登機時間：龍門架上下機的 tick 數與舊公式相同；原地、協助登機、破解各自套用正確的倍率。
13. 對接手術：對接中的駕駛員可以排入並完成義肢手術；不在對接狀態時照原版拒絕。
14. 對接換模塊：換武器模塊時武器正確切換；換到一半時徵召駕駛員，待處理工作被取消，模塊掉在龍門架旁。
15. 鹵獲：三種模式各跑一次；需破解模式下破解完成前不能拆模塊，完成後自毀比例接近設定值。

## 12. 決策紀錄

### 12.1 第一輪（2026-12-18）

| # | 問題 | 決定 | 影響的章節 |
|---|------|------|-----------|
| 1 | 均衡護甲模式是否預設開啟 | **預設開啟** | §8.2、§8.3 |
| 2 | 能力放在哪個槽位 | **Core 槽**（不新增 Cockpit 槽） | §0、§2.1 |
| 3 | 野外停機的機體 | **可被攻擊、可被奪取；3×3；可當掩體** | §3 |
| 4 | 永久鎖定是否提供強制分離 | **提供，只能在對接時進行** | §4 |
| 5 | 協助登機的工作類型 | **搬運之外也允許醫生和救援** | §5.2 |
| 6 | 無人駕駛控制模型 / 是否與真人互斥 | **D1+ 可徵召直控；不互斥** | §6.1、§6.3 |
| 7 | 回收量與核心歸零 | **核心歸零進入可拖回的癱瘓狀態**；回收量原定受工藝技能影響，P1 實作時改為沿用原版建築拆除比例 | §7.2、§7.4 |

### 12.2 第二輪（2026-12-18）

| # | 問題 | 決定 | 影響的章節 |
|---|------|------|-----------|
| 1 | 無人機種族方案 | **非人形 ToolUser**（自訂非有機 FleshType） | §6.2 |
| 2 | 癱瘓機體要不要依質量降低搬運速度 | **不用** | §7.4 |
| 3 | FieldDock「上鎖」的效果 | **延長破解時間**（不提供完全禁止） | §3 |
| 4 | 強制分離的數值 | **先填暫定值，實測後調整** | §4 |
| 5 | 過量傷害門檻 | **50%** | §7.4 |
| 6 | 無人機在殖民者列的顯示方式 | **只在徵召時與殖民者混排** | §6.1 |

### 12.3 尚未決定

- **敵方奪取 FieldDock 的預設值**：P2 先以每人每台 35%、25 格、破解倍率 ×4 實作，都能在設定頁調整；實際遊玩後再確認。
- **強制分離的數值**：P2 先以 §9.3 的暫定值實作，全部是能力參數；實際遊玩後再調整。
- **敵方鹵獲模式的預設值**（§7.5）：P1 先以建議值實作（「需破解」、自毀機率 25%），兩者都能在設定頁調整；實際遊玩後再確認。
- **無人機返航門檻的預設值**（§6.4）：P4 以結構值 40%、燃料 20%、彈藥全空實作，守備半徑暫定 25 格，都能在設定頁調整；實際遊玩後再確認。
- **`Unmanned` 是否預設需要燃料**（§6.4）：暫定不需要（`requiresFuel = false`）。

### 12.4 計畫外新增：武器架元件 `CompWeaponRack`

讓模塊存放駕駛員自己帶來的一把武器（`CompModuleWeapon` 的武器是模塊自動生成的）。物品形態和穿戴形態都要加 `Exosuit.CompProperties_WeaponRack`（可選 `maxMass`），穿戴形態的 `tickerType` 要是 `Normal`。

- **下機**：指定放在架上的武器、或步行時不能裝備的武器留在架上；其他武器跟著駕駛員走。
- **上機**：架上的武器自動回到手上，原本手上的武器換到架上；已拿出模塊武器時不搶。
- **倒地**：手上的武器收回架上，恢復後自動拿回。
- **損壞**：武器架完全損壞時武器掉在地上；機體癱瘓、拆解、擊毀時武器都保留。
- **繪製**：沿用 `PawnRenderNodeProperties_ApparelWeaponHolder`。

---

## 附錄 A：介面變更總表

把各節提到的介面變更集中列出，方便排工和做 UI 一致性檢查。

| 位置 | 變更 | 來源 |
|------|------|------|
| 龍門架 Gizmo | 協助登機開關、立即送上機 | §5.2 |
| 龍門架 Gizmo | 無人出擊、召回、解除母港、警戒時自動出擊、整備完成後自動再出擊 | §6.4 |
| 龍門架 Gizmo | 強制分離（需確認視窗） | §4 |
| 龍門架 Gizmo | 破解敵方機體（鹵獲需破解模式） | §7.5 |
| 野外停機點 Gizmo | 上鎖 | §3 |
| 龍門架檢視字串 | 支援的功能（旗標）、對接中的駕駛員、無人機出勤中、敵方鎖定與破解進度 | §2.5、§2.2、§6.4、§7.5 |
| 駕駛員 Gizmo | 原地下機（懸停時預覽落點；不能下機時 disabled 並顯示原因）、下機並交給 AI | §3、§2.3、§6.3 |
| 無人機 Gizmo | 徵召、改設母港、返航門檻覆寫 | §6.1、§6.4 |
| ITab 機體分頁 | 能力列表（標示來源核心）、損壞槽位的紅色標記與「拆除回收」預估產出、對接中可換模塊、登機時間預估 | §2.1、§7.2、§2.2.1、§2.6 |
| 右鍵選單 | 倒地殖民者：送上龍門架登機；癱瘓機體：拖回龍門架、原地拆解回收；無人機：登機 | §5.2、§7.4、§6.3 |
| 確認視窗 | 上永久鎖定機體、強制分離 | §4 |
| 資訊卡與屬性 | 能力說明、`MF_BoardingTicks`、`MF_PilotBoardingSpeed` | §2.1、§7.2、§2.6 |
| 進度條 | 原地上下機、協助登機、敵方破解上鎖、鹵獲破解 | §2.6、§3、§7.5 |
| 殖民者列 | 徵召中的無人機與殖民者混排 | §6.1 |
| 設定頁 | 戰鬥平衡（預覽表、一鍵回到框架原始）、模塊損毀與鹵獲、停機與登機、無人駕駛 | §2.4、§8 |
| 訊息 | 無可返航的龍門架、徵召中達到返航門檻、模塊完全損壞、機體癱瘓 | §6.4、§7 |
