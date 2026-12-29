# Quaxly.McpBridge

面向 **`Quaxly.DesktopHost`** 的独立 `netstandard2.1` 插件（**零依赖 `Quaxly.PartyConnector`**），在 Pokémon TCG Live 桌面客户端 Mono 进程内暴露本地只读环回接口 `http://127.0.0.1:27182/`，供外部 AI Agent / MCP Server 实时读取结构化局面并同步驱动客户端操作。

---

## 核心特性

- **零侵入私服 & 零依赖 `PartyConnector`**：纯客户端插件，只依赖 `Quaxly.PatchRuntime`、`0Harmony` 与游戏自身 `Managed/` 程序集。
- **主线程安全调度**：通过 `UnityMainThreadDispatcher.Instance().Enqueue(...)` 将所有局面读取、合法动作枚举与操作执行派发回 Unity 主线程执行。
- **完整且超紧凑的结构化局面（`/state` + `/poll`）**：
  - 直接读取 `MatchManager` 与 `MatchBoard`，以单行 JSON（`Formatting.None` + `NullValueHandling.Ignore`）输出桌面信息，省略空集合与默认值。
  - **对局级短 ID（`ShortIdRegistry`）**：实体与动作分别映射为 `e1..eN`、`a1..aN`（保留盖牌奖赏卡 `PRIVATE0..N`），同时向后兼容完整 36 位 GUID。
  - **宝可梦紧凑签名与动态数值**：`hp` 与 `retreatCost` 输出实时有效值（偏离基础值时附带 `baseHp` / `baseRetreatCost`）；招式输出为 `"Name {Cost} Dmg* (->Preview) [aN]"`（`*` 表示带额外效果文本，`(->Preview)` 与动作 `previewDamage` 在实时预览与印刷值不同时附带）；特性输出为 `"[Ability] Name [aN]"` / `"[Passive] Name"` / `"[Triggered] Name"`（过滤 `<empty>` 占位），对方宝可梦省略 `[aN]` 与 `(->...)`。
  - **手牌、效果与弃牌区压缩**：`self.hand` 采用紧凑字符串（`"eN:CardName"`，仅宝可梦附带 `[cardSourceId]`）；`effects` / `playerEffects` 合并客户端正/负面状态并输出为紧凑字符串（`"[P|N] Source: Type Val (Duration)"`，`[P]`/`[N]` 标明正负极性，`Val` 为无符号数值，覆盖宝可梦 `CardInfo` 与玩家级 `PlayerInfo` 状态，过滤纯视觉 VFX，异常状态读取 `SpecialConditionEffect.effectTag` 并保留伤害数值如 `Burned 20`/`Poisoned 10`/`Confused 30`/`Paralyzed`/`Asleep`）；弃牌堆与放逐区按 `{ cardName: count }` 聚合计数；`attach`/`evolve` 合法目标聚合为 `targetIds: [...]`。
  - **本地化选择提示与复刻招式预览**：通过 `MatchLocalizationUtils` 解析 `plLocID` 暴露原生 `pendingSelection.prompt`（覆盖 `TextSelection`、`EntitySelection`、`ReparentSelection`、`DamageSelection`），并在无来源换前场时自动兜底 `"Choose a new Active Pokémon"`；`ActionSelection` 选项同步暴露印刷 `damage` 与实时 `previewDamage`（如 `Night Joker`）。
- **赛后回大厅与卡组/收藏管理**：`ReturnToLobbyController` 自动跳过 `MatchResultsScreenOverlay` 结算页与关闭残留 `RewardOverlaysController` 奖励弹窗（令牌锁并发保护、超时防死锁）；`DeckMutationController` 支持收藏查询与卡组增/删/改，统一返回 `playableModes`（`{ validRule, friendMatch, testDeck }`）与 `missingCards`（绝不自动合卡，新建卡组等待服务端落库返回真实 Base64 `deckId`）。
- **Battle Log 游标增量与即时事件白名单（`BattleLogTracker`）**：`/state?since=<seq>` 附带单行 `newEvents`（标签 `[T* OPP]` / `[T* ME]` / `[T* SYS]`），默认返回对手/系统事件并白名单放行我方高信息量即时结果（抽牌、拿奖赏、硬币正反、揭示），继续过滤己方主动打牌/贴能等已知动作。
- **UI 与网络 100% 同步**：不模拟鼠标点击，而是直接调用客户端原生 `MatchUserOperations`、`InputRequestOperation` 与 `MulliganController` 完成流程，画面动画与弹窗关闭完全同步。

---

## 关键实现细节（UI 与网络同步）

1. **多段弹窗同步（`SelectionTracker` + `ActionExecutor`）**
   - 通过 Harmony Hook `InputRequestOperation.RunOperation`、`OnFinished` 与 `ForceCompleteOperation`，实时追踪当前活跃的 `InputRequestOperation` 实例及其 `selectionRequest`、`associatedSelectionMenu`。
   - 回复选择时先拷贝 `selectionRequest.CopySelection()` 并填充答案，调用 `answered.ValidateSelection()` 做原生约束校验。
   - 校验通过后按严格顺序执行 3 步：
     1. `associatedSelectionMenu?.DismissSelectionMenuByInterrupt()`（关闭正在显示的 Unity 弹窗并清理高亮）
     2. `InputRequestOperation.OnFinished(originalSelectionRequest)`（注意必须传入**原始 `selectionRequest` 引用**，内部会检查 `finishedSelection == this.selectionRequest` 后才清理 `currentlyRequesting` 与选牌状态）
     3. `MatchUserOperations.SelectInput(answered, matchId)`（向对局引擎/服务端发送选择结果）
   - 实测支持 `TextSelection`、`ActionSelection`、`EntitySelection`（含赤松异色基本能量等复杂分组约束、牌库检索自动通过 `updatedEntities`/`MatchManager` 还原卡名与真实 `entityId`）、`ReparentSelection`、`DamageSelection` 的单步及多段连续结算，以及 `MulliganController` 调度确认弹窗（`MulliganConfirm`）。

2. **主阶段与 Setup 阶段合法动作枚举**
   - 通过反射读取 `MatchInfo.accountID`（私有/内部字段）后，直接调用 `MatchUserOperations.CanPlaceCard / CanAttachCard / CanEvolveCard / CanUseCard / CanEndTurn` 与 `match.canRetreat` 枚举当前全部合法操作。
   - 完整覆盖前排/备战区（`Player1Active`/`Player1Bench` 等）、竞技场（`BoardPos.BoardStadium`）、可贴附至对手宝可梦的道具、手牌动态 `GetUseActions(false)`、场上宝可梦与竞技场主动效果，以及弃牌堆特性。
   - Setup 阶段 `CanPerformNewActions` 为 `false`，枚举器兼容 `IsSetupPhase` 并通过 `endTurn` 完成布场就绪。

---

## 构建与部署

### 构建（.NET 10 SDK）

```powershell
dotnet build Quaxly.McpBridge.csproj -c Release `
  -p:HostDir="<path-to-Quaxly.DesktopHost-bin>" `
  -p:ManagedDir="<path-to-PTCGL>\Pokemon TCG Live_Data\Managed"
```

### 部署到 `Quaxly.DesktopHost`

> 注意：`Quaxly.DesktopHost` 的 `PluginCatalog` 使用 `SearchOption.TopDirectoryOnly` 扫描插件目录，请将 `Quaxly.McpBridge.dll` **直接放在插件目录顶层**（不要再套一层子目录）。

#### 方式 A：使用 Quaxly 启动器（推荐）

将 `Quaxly.McpBridge.dll` 直接放入启动器的第三方插件目录：

```text
%APPDATA%\Quaxly TCG\Quaxly.DesktopHost.Plugins\Quaxly.McpBridge.dll
```

> **重要**：请勿放入同级的 `Quaxly.DesktopHost\` 目录，启动器热更新时不会保留该目录下的额外文件。

可在启动器的 **设置 → 自定义设置（JSON 配置）** 中配置开关或端口（默认 `27182`）：

```json
{
  "Quaxly.McpBridge": {
    "enabled": true,
    "port": 27182
  }
}
```

#### 方式 B：独立手工安装主宿主（无启动器）

```text
<PTCGL 客户端根目录>\Quaxly\
  ├─ Quaxly.DesktopHost.dll
  ├─ Quaxly.PatchRuntime.dll
  ├─ 0Harmony.dll
  └─ plugins\
       └─ Quaxly.McpBridge.dll
```

默认监听 `http://127.0.0.1:27182/`，也可通过 `quaxly-config.json`（`"port"`）或环境变量 `QUAXLY_MCP_PORT` 修改端口。

---

## 本地 HTTP API

| 接口 | 方法 | 说明 |
| :--- | :--- | :--- |
| `/health` | `GET` | 插件状态、版本、`sceneName`、`inLobby`、`inMatch`、`matchId` |
| `/poll` | `GET` | 极简轮询状态（`turnNumber`、`latestEventSeq`、`isOperationProcessing`、`hasSelection`、`selectionId`、`gameOver`），供客户端等待推进时高频调用 |
| `/state` | `GET` | 紧凑结构化 `MatchBoard` 与当前 `pendingSelection`；支持可选 `?since=<seq>&includeSelf=<bool>` 附带增量 Battle Log (`newEvents` / `latestEventSeq`) |
| `/events` | `GET` | 独立查询 Battle Log 增量事件流（`?since=<seq>&includeSelf=<bool>`，默认只返回对手与系统事件） |
| `/actions` | `GET` | 当前模式（`main` / `selection` / `wait`）及枚举出的合法动作或弹窗选项 |
| `/action` | `POST` | 执行主阶段动作或提交弹窗答案 |
| `/match/return-lobby` | `POST` | 跳过结算与奖励弹窗并返回大厅（支持可选 `timeoutMs` / `force`） |
| `/decks` | `GET` | 获取卡组列表与当前出战卡组；支持 `?includeCards=true&deckId=...` 附带卡表详情（小批量 `<=3` 套时附带 `playableModes` 与 `missingCards`，只读零副作用） |
| `/decks/select` | `POST` | 按 `deckId` 或 `deckName` 切换指定赛制（`Standard`/`Expanded`/`TrainerTrials`）的出战卡组 |
| `/decks/test` | `POST` | 对指定卡组（或当前出战卡组）发起离线 Test Deck 人机测试，支持可选 `aiDeckId`/`aiDeckName` |
| `/decks/matchmaking` | `POST` | 选中卡组并进入在线匹配队列（支持 `gameplayType: "Ranked" \| "Casual"` 与 `gameMode`；`Ranked` 仅限 `Standard`，缺卡时返回明确提示） |
| `/collection` | `GET` | 查询玩家收藏与持有数量（`?query=&ids=&set=&format=&category=&ownedOnly=true&limit=30`，返回 `formats: ["std","exp","tt"]`） |
| `/decks/create` | `POST` | 通过标准 PTCGL 卡表文本或 `cards` 字典新建并校验卡组（等待服务端落库返回真实 Base64 `deckId`、`playableModes` 与 `missingCards`，绝不自动合卡） |
| `/decks/update` | `POST` | 修改卡组（改名、整表替换或 `changes` 增量 `add`/`remove`/`set`/`replace`，支持失败回滚与严格精确查找，返回 `playableModes` 与 `missingCards`） |
| `/decks/delete` | `POST` | 按精确 `deckId` 或精确 `deckName` 删除卡组 |
| `/cards` | `GET` | 按需查询卡库完整卡效与招式文本（`?ids=...&names=...`，逗号分隔） |
| `/debug/snapshot` | `GET` | 抓取当前 Unity 内部诊断标志位与完整局面快照（同时支持游戏内按 **`F9`** 快捷键写入 `~/.ptcg-mcp/debug/bridge-snapshots.jsonl`，可通过 `PTCG_MCP_DEBUG_DIR` 覆盖） |
| `/debug/marks` | `GET` | 读取近期已标记的诊断快照记录（`?limit=20`） |

### `POST /action` 请求示例

- **主阶段动作**：
  - `{"type": "place", "entityId": "e3", "targetPos": "Player1Active"}`（支持 `Player1Active` / `Player1Bench` / `Player2Active` / `Player2Bench` / `BoardStadium`）
  - `{"type": "attach", "entityId": "e4", "targetEntityId": "e12"}`
  - `{"type": "evolve", "entityId": "e14", "targetEntityId": "e12"}`
  - `{"type": "use", "entityId": "e2", "actionGuid": "a7"}`
  - `{"type": "attack", "entityId": "e14", "actionGuid": "a12"}`
  - `{"type": "retreat"}` / `{"type": "endTurn"}` / `{"type": "concede"}`
- **弹窗选择（`type: "selection"`）**：
  - `MulliganConfirm`：`{"type": "selection", "selectedIndex": 0}`
  - `TextSelection` / `ActionSelection`：`{"type": "selection", "selectedIndex": 0}`
  - `EntitySelection`：`{"type": "selection", "entityIds": ["e10", "e11"]}`（或 `groupSelections`；`revealOnly` 传 `[]`）
  - `ReparentSelection`：`{"type": "selection", "transfers": [{"entityId": "e1", "targetEntityId": "e2"}]}`
  - `DamageSelection`：`{"type": "selection", "damage": [{"entityId": "e2", "newDamageCounters": 3}]}`
  - 兜底自动选择：`{"type": "selection", "auto": true}`

---

## 实机测试记录

已在 Pokémon TCG Live 1.45.1 桌面端 **Test Deck（离线测试对局）** 中连续运行 **82 步**全自动测试，零卡死、零弹窗残留，实测通过：
- 开局猜硬币（`TextSelection`）与 Setup 铺场/就绪；
- **Crispin（赤松）** 完整三段式多效果弹窗（牌库异色能量筛选 + 上手 + `ReparentSelection` 贴能）；
- **Ultra Ball** 二段式弃牌检索、**Boss's Orders**、**Switch**、**Energy Switch**、**Judge**、**Cyrano**、**Dusk Ball**；
- 宝可梦特性（`Mega Kangaskhan ex - Run Errand`）与击倒后换人弹窗。

---

## 适用范围与免责声明

本项目仅用于**单机 Test Deck 测试**及**自建 `Quaxly.Party` 私服联机实验**，请勿用于官方正式服自动代打。
