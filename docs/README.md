# 文档索引

> 当前分支为 `0.2.22` **最简版**：统一轮廓 + 两种填充 + 透明剔除 + mask 调试视图 + 主相机视锥 + 单位全等级/静态单等级 LOD + 深度/类别单次 MRT 绘制，
> 外加可选的夜视噪点与中心角度限制。完整配置版见标签 `v0.1.1`。

| 文档 | 内容 |
| --- | --- |
| [01-requirements.md](01-requirements.md) | 可验收的需求清单与明确不做的边界 |
| [02-findings.md](02-findings.md) | 旧原型的失效机理与可复用结论 |
| [03-architecture.md](03-architecture.md) | 新管线、通道表、合成数学、性能与已知限制 |
| [04-configuration.md](04-configuration.md) | 全部配置项与调参建议 |
| [05-test-and-release.md](05-test-and-release.md) | 手动部署、5 个固定测试场景、验收清单、基线标签 |
| [06-build.md](06-build.md) | 构建前置条件、Unity batchmode、产物、排错 |
| [09-proto-0044-approx.md](09-proto-0044-approx.md) | 旧原型存档说明（只读参考） |

建议阅读顺序：`01 → 03 → 05`。视觉验收以 `05` 为准。
