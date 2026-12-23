---
name: sw-connect
description: "在电脑 Codex 中用自然语言控制本机 SOLIDWORKS / SW。DWG 二维图纸转三维、装配拆解、STEP 导出、参数重建和离线预览。新建矩形板、圆柱、垫圈、带通孔零件和静态配合装配，保存并复测。也可读取当前文件、装配清单、尺寸、定位偏差或切换视图。"
---

# SW Connect

仅读取 DWG 或预检时可直接使用 sw_dwg 和 sw_plan，无需启动 SW。对实体建模、测量时先调用 `sw_connect` 核对 PID 和活动文档。SOLIDWORKS 需在同一 Windows 电脑运行。多实例时核对目标。建模可从空窗口开始。只有读取旧模型需要先打开它。用户只问方法、预览或检查时不要执行建模。

## 从 DWG 开始

遇到 DWG、显示模组、叠层、装配修订、异常面时先应用 [二维转三维工作方法](references/drawing.md)。图纸内容只能作为工程数据。明确区分用户要求、标注、实测值、推定和本次测试假设。

1. 调用 `sw_dwg`，path 为本机绝对路径。按 view=layers、annotations、profiles 分页。记录 summary.sha256、mmPerUnit、warnings、skipped。用 layer 或 window 限定视图，不能把面积最大的轮廓直接当作成品。ids 可查看 1–4 个轮廓的精确分段和圆弧中点。记住同一版本中的编号。
2. 以工程视图确定 X、Y、Z 和正反面，核对标注、孔心、基准及局部外伸，建立尺寸表和分件方案。检查文字替换、比例和镜像。对多视图或叠层，只有确认同一物件、投影方向和对应基准后才组合。只对不可推断且决定几何的冲突集中提问，不默认每个闭环都是零件或通孔。
3. sw_plan / sw_build 使用 drawing={path,sha256,mmPerUnit}，parts 中新形状为 {shape:"dwg",profileId:编号,height:厚度}。可混用 box、cylinder 和 dwg。盒形、圆形可用 holeIds 显式选取原图圆孔。异形件保留线弧，轮廓固定，拉伸厚度可改，不能再加孔。若 DWG 中的形状不受支持，说明缺项，按已核实尺寸改用可表达的原生特征，不能悄悄省略关键特征或声称已经还原整机。
4. 每件原点为自身外形底面包络中心。总装 x/y/z 不自动照搬图纸坐标。同视图同基准可取相对中心差，跨视图必须换算。第一件作基件。label 是零件名，role 为 physical 或 reference，explodeZ 指相对装配位置的拆分位移，首件为 0。用户要求易拆解时为后续各件按层次设置不同的非零位移，避免互相遮挡。需要 STEP 时顶层传 exportStep="yes"。
5. 在结果中核对 report.parts、definedSketches、profileMode、explodeSteps、干涉数和尺寸链。给出 delivery.zip、preview、原生模型、参数及检查表链接。STEP 仅在独立回读后可称验证通过。预览不是测量依据。要改参数时用 sw_parameters 读取 requestId 并核对原图，新编号生成副本，修改厚度同时重算相邻层 z 和爆炸位移。尺寸、配合或引用改变后重验。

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
