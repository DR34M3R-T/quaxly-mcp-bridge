# Changelog

All notable changes to `Quaxly.McpBridge` will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.3.2] - 2026-12-30

### Fixed
- `SelectionExecutor` 关闭 `ActivePromotionDragMenu` 时安全关闭 `messageBar` 并清理 `initialActiveCard`，修复多备战撤退后横幅残留及下次昏厥换人 3D 卡位重叠。
- `SelectionExecutor` 在 `associatedSelectionMenu == null` 时通过 `SelectionOverlayOpener` 兜底关闭已打开的选牌弹窗。
- 修复 `search_collection` 的训练家子类型识别（`Supporter`/`Item`/`Tool`/`Stadium`）、省略非宝可梦卡的 `"stage": "<null>"`、`CardInfoService.StripRichText` 还原 `<sprite=...>` 属性图标。
- 修复撤退弃能 `EntitySelection` 误带 `"hp": 0` 及 Setup 切 T1 时的 1 帧标志位滞后。

### Changed
- 瘦身 `EntitySelection` 载荷（移除 `details.originCard`、同区 `pos` 提升至组级、单 `groupTag` 去重、公开区省略 `unavailable`）。
- 将 `F9` 诊断快照默认路径统一至 `~/.ptcg-mcp/debug/bridge-snapshots.jsonl`（支持 `PTCG_MCP_DEBUG_DIR` 覆盖）。

## [0.3.1] - 2026-12-28

### Changed
- 源码按语义重组为 `Server/`、`Cards/`、`Decks/`、`Diagnostics/`、`Match/{Actions,Lifecycle,Selection,State}/` 及 `ClientContext`。
- 全量收敛 129 处匿名类型为强类型 DTO（`*Models.cs`），`Release` 产物 `Quaxly.McpBridge.dll` 由 245 KB 瘦身至 173 KB。
- 合并重复卡组辅助逻辑并清理未使用死代码。

### Added
- 新增离线单元测试工程 `tests/Quaxly.McpBridge.Tests/`（覆盖 `Server`、`Cards`、`Decks`、`Match` 纯逻辑与 DTO 契约）。

## [0.3.0] - 2026-12-26

### Added
- 新增 `POST /match/return-lobby`（`ReturnToLobbyController`）：支持令牌锁并发保护、超时取消防死锁、自动跳过 `MatchResultsScreenOverlay` 结算页与关闭残留 `RewardOverlaysController` 奖励弹窗。
- 新增收藏查询与卡组 CRUD（`DeckMutationController`）：`GET /collection`（基于 `DeckValidationManager.IsCardValidForGameMode` 输出干净的 `formats: ["std","exp","tt"]`）、`POST /decks/create`（异步等待 `SaveDecksToServiceAsync` 返回真实服务端 Base64 `deckId` 与 `setActiveSuccess`）、`POST /decks/update`（改名 / 整表替换 / 增量 `add`/`remove`/`set`/`replace`，支持失败回滚与严格精确查找）、`POST /decks/delete`。
- `GET /decks?includeCards=true`（小批量 `<= 3` 套、只读零副作用）及 `create`/`update` 统一返回 `playableModes`（`{ validRule, friendMatch, testDeck }`）与 `missingCards`（保留原有 `validStandard`/`validExpanded`）。
- `ActionSelection` 选项新增 `damage` 与实时 `previewDamage`（如 `N's Zoroark ex` 的 `Night Joker` 复刻招式动态伤害预览）。

### Changed
- `DeckController.StartMatchmaking` 显式拒绝非 `Standard` 的 `Ranked` 队列，并在卡组仅因缺卡不可排位时给出明确提示（仍可用于 Test Deck / 好友战）。

### Fixed
- 修复 `SpecialConditionEffect` 误将 `e.intVal` 强转为 `SpecialConditionType` 的 Bug，改为读取 `sce.effectTag` 并保留伤害值（`Poisoned 10`、`Burned 20`、`Confused 30` 等，`Paralyzed`/`Asleep` 不带数值）。

## [0.2.1] - 2026-12-26

### Changed
- `effects` 与 `playerEffects` 紧凑字符串改为 `[P]`（正面增益）/ `[N]`（负面限制）极性前缀 + 无符号数值 `Val`（`"[P|N] Source: Type Val (Duration)"`），统一 `ModifyDamage`、`ModifyRetreat`、`ModifyHP` 的语义方向（如 `"[P] [Ability] Diamond Coat: ModifyDamage 30"`、`"[N] Gravity Gemstone: ModifyRetreat 1"`、`"[N] Mind Bend: SpecialConditionEffect Confused"`）。

### Fixed
- `self.playerEffects` / `opponent.playerEffects` 接入 `MatchManager.myPlayerInfo` / `opPlayerInfo` 的 `posStatusEffects` / `negsStatusEffects`，修复 `Budew`（`Itchy Pollen` 封物品）与 `Fezandipiti ex`（`Flip the Script` 每回合一次）等玩家级状态缺失的问题。

## [0.2.0] - 2026-12-26

### Added
- 宝可梦状态新增实时有效 `hp` 与 `retreatCost`（优先读取 `CardInfo.totalHP`/`retreatCost`，并以 `StateInformation { isGameActive = true }` 兜底；偏离基础值时附带 `baseHp`/`baseRetreatCost`），同步覆盖 `SerializeEntitySelection` 与 `DescribeEntity`。
- 我方前场宝可梦的攻击动作新增实时伤害预览 `(->Preview)` 与 `previewDamage`（支持精准数值、`min~max` 区间、`min+` 无限掷硬币与 `0` 免疫；与卡面一致时省略）。
- 合并 `CardInfo.posStatusEffects` / `negsStatusEffects`（覆盖特草、道具、场地与特性增益），并将 `SpecialConditionEffect` 语义化为 `Burned`/`Poisoned`/`Confused`/`Paralyzed`/`Asleep`。
- `pendingSelection` 新增本地化 `prompt` 字段（基于 `plLocID` 与 `MatchLocalizationUtils.UpdateSelectionLocStrings`），无来源换前场时兜底 `"Choose a new Active Pokémon"`。

### Changed
- **Breaking Change**：`self.hand` 由对象数组调整为紧凑字符串数组（`"eN:CardName"` / `"eN:PokemonName [cardSourceId]"`）；`effects` / `playerEffects` 调整为紧凑字符串数组（`"Source: Type +Val (Duration)"`，省略默认 `UntilCanceled`、去除 `MatchLogic.` 前缀并过滤 `VFXEffect`/`PassiveVisualEffect`/`EvolveEffects`）。需与 `agy-ptcg-mcp v0.2.0` 配套升级。
- `BattleLogTracker` 对手事件前缀由 `[T* AI]` 统一为 `[T* OPP]`，兼容好友战、排位赛与 Test Deck。

### Fixed
- `LocalHttpServer.ParseQueryString` 先将 `+` 解码为空格再调用 `Uri.UnescapeDataString`，修复含空格卡名/卡组名查询返回空结果的问题。
- 过滤引擎无特性宝可梦的 `[Passive] <empty>` 占位项；完善 `info is null` 时 `allValidAreSelfBench` 推断保护。

## [0.1.0] - 2026-12-25

### Added
- 独立 `netstandard2.1` `Quaxly.DesktopHost` 插件（零依赖 `Quaxly.PartyConnector`），在 Pokémon TCG Live 进程内暴露本地环回 HTTP 接口（默认 `http://127.0.0.1:27182/`，支持 `QUAXLY_MCP_PORT` 与 `quaxly-config.json` 配置）。
- 完整 HTTP 接口：`/health`、`/poll`、`/state`、`/events`、`/actions`、`/action`、`/decks`（支持分页与 `previewCards`）、`/decks/select`、`/decks/test`、`/decks/matchmaking`（支持 `Ranked`/`Casual` 匹配及赛后返回大厅）、`/cards`（按功能签名去重）。
- 紧凑单行局面序列化（`ShortIdRegistry` 对局级短 ID `e1`/`a1`、`PRIVATE*` 奖赏卡保留、招式与特性紧凑签名、聚合弃牌区/放逐区/`targetIds`）。
- 基于 Harmony 的多段弹窗与客户端状态同步（`TextSelection`、`ActionSelection`、`EntitySelection`、`ReparentSelection`、`DamageSelection`、`MulliganConfirm`）。
- `BattleLogTracker` 增量战报与我方高信息量即时事件白名单（抽牌、拿奖赏、硬币、揭示），支持按 `matchId` 自动隔离对局作用域。
- `DebugSnapshot` 游戏内 **`F9`** 瞬时诊断快照热键（写入 `%LOCALAPPDATA%\Quaxly.McpBridge\debug-snapshots.jsonl`）及 `GET /debug/snapshot`、`GET /debug/marks` 接口。

### Fixed
- 限制 `BoardPos.BoardStadium` 仅对场地卡枚举，避免物品/支援者误匹配。
- Setup 阶段基于原生 `CanEndTurn` / `match.canEndTurn` 判断就绪状态，支持正常开局与对手重抽后的二次放怪/确认。
- 为每次 `MulliganConfirm` 弹窗分配唯一 `selectionId`（`mulligan-confirm-<seq>-<mode>`），修复双方连续重抽时弹窗识别问题。
- 主阶段动作执行前增加原生 `Can*` 合法性预校验，防止进化替换 `entityId` 后误用旧 ID 导致客户端静默失效。
