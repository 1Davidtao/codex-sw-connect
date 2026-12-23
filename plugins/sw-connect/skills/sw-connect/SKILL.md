---
name: sw-connect
description: "在电脑 Codex 中用自然语言控制本机 SOLIDWORKS / SW。新建矩形板、圆柱、垫圈、带通孔零件和静态配合装配，保存并复测。也可读取当前文件、装配清单、尺寸、定位偏差或切换视图。"
---

# SW Connect

先调用 `sw_connect` 核对 PID 和活动文档。SOLIDWORKS 需在同一 Windows 电脑运行。多实例时核对目标。建模可从空窗口开始。只有读取旧模型需要先打开它。用户只问方法、预览或检查时不要执行建模。

## 把自然语言变成新模型

1. 根据用户给出的尺寸或可核实的图纸确定轴向、形状、层次和定位。先量后画，使用 [精度规则](references/precision.md)。缺少影响几何的必要尺寸时集中询问。不要擅自把复杂形状、螺纹、盲孔或运动配合简化为基础几何。插件只新建，不覆盖旧模型。
2. 用毫米组织 parts 数组。box 使用 length、width、height，cylinder 使用 diameter、height。x、y、z 是底面中心的总装坐标，默认 0，第一件必须为原点。局部 holes 数组每项为 x、y、diameter，沿 Z 贯穿。color 用 #RRGGBB。重复件用完全相同的几何、孔顺序和颜色。静态组件沿各轴与总装基准配合，不随相邻零件厚度自动跟随。
3. 先用 `sw_plan` 预检。新任务生成唯一 requestId（1–40 个英文字母、数字、下划线或连字符）。核对名义范围、边距和接触面。用户要求实际建模时用相同参数加 sw_connect 返回的 pid 调用 `sw_build`。同一任务超时后先查结果，重试沿用编号。参数变更用新编号。不要用脚本或任意路径作为参数。
4. 例「100×60×8 底板上居中装 60×40×12 垫块」对应以下预检参数，替换编号后使用。

```json
{"requestId":"pad_demo_01","parts":[{"shape":"box","length":100,"width":60,"height":8},{"shape":"box","length":60,"width":40,"height":12,"z":8}]}
```

5. 核对 reopened、report.parts、mates、holes、volumeMm3 和 interferences。干涉大于零必须明确报告。reused 表示复用了历史报告，不能声称刚复测。新建后重新连接，用 sw_position 等复核指定边距。给出实际保存路径和实测摘要。失败时说明已保留的目录，避免盲目重建或关闭用户文档。

## 读取和测量

确认标题、路径、配置、dirty 与 needsRebuild。切换文件或配置后重新连接，每次传回原样的 document。遇到文件变化停止使用旧读数。重建未完成的结果标为暂测，勿自动保存。

1. 装配先执行 `sw_components`，按 next 分页至 null。复制返回的完整实例名，区分隐藏、压缩、未解析、重复、子装配和叶零件。按需求量完各叶件。活动单件调用测量工具时省略 component。
2. 用 `sw_dimensions` 分页读取特征公开的尺寸和单位。与图纸标注、几何独立比对。草图关系、所有公差和工程图标注不在该清单中。按本技能的 [精度规则](references/precision.md) 进行测量和核对。已加载 sw-precision 时直接沿用。
3. `sw_geometry` 检查总装坐标下的实体极值及异常体数量，曲面体只计数。用 `sw_position` 指定 outer、inner、axis 复核定位，已知两端目标时同时传 targetStart 和 targetEnd。正轴从小到大，startAtMin 指最小坐标端。先从图纸确定接口端朝向。整体外伸、局部基准、孔心及倒角需分开核对。不可将投影距离当作最短间隙。工具不自动核准公差或加工可行性。
4. 逐项记录实测差值。命名不明确、存在异常实体、引用丢失或版本冲突时给出证据与待核对项。不能量到的尺寸不能填零或从示例推测。仅在用户要求调整视角时调用 `sw_view`。现有模型的原位修改和格式转换不在本工具范围内。
