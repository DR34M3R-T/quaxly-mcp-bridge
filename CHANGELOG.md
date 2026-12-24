# Changelog

All notable changes to `Quaxly.McpBridge` will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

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
