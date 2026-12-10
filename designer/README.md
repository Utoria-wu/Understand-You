# Data Control 设计参考

[数据接入指南](数据接入指南.md)

| 组件 | 来源 | 图片 | 示例代码 |
| --- | --- | --- | --- |
| Chart · 趋势图 | [Spell UI / Chart](https://spell.sh/docs/chart) | [官方示例截图](chart/spell-chart.png) | [用户提供的 Demo](chart/demo.tsx) |
| Chart · 点、线与刻度 | [Apple HIG / Charts](https://developer.apple.com/design/human-interface-guidelines/charts) | 官方文档的 Stocks 与 Health 示例 | — |
| Chart · 参考线段 | [Datawrapper / Missing data in line charts](https://www.datawrapper.de/docs/missing-data-in-line-charts) | 官方文档的虚线示例 | — |
| 筛选行 · 仅占比段及色标提亮 | Sure Finance 的 DS::ActionRow，本地项目 `app/components/DS/action_row.rb` | [桌面版实测效果](interaction/hover.png) | [桌面控件样式](../src/Window.xaml) |

| 目录与排除明细 · 展开收起 | 本项目桌面交互 | [实录动图](interaction/disclosure.gif) | [桌面实现](../src/Desktop.cs) |
| 圆环 · 扇区悬停 | 本项目桌面交互 | [扇区与圆心读数](interaction/ring-hover.png) | [桌面实现](../src/Desktop.cs) |

![Spell UI Chart 官方 BTC / USD 示例](chart/spell-chart.png)

**在桌面版中的用途**　文件数量、SQLite 表行数。相邻记录以平滑曲线相连，悬停时突出一个数据点并就近显示读数。[趋势悬停预览](chart/trend-hover.png)。曲线连接有读数的日期，保留日历间隔。对应实现见 [Trend.cs](../src/Trend.cs)。

**参考起点**　借鉴 Apple 用点强调关键值、简化交互图刻度的做法，以及 Datawrapper 用虚线表达假设的做法。在首个采集日前一天绘制等高的空心点，用浅蓝虚线连到首日。横轴标「起点」，悬停显示取值日期。实测段使用蓝色实线，画布保持纯白。

**维护方式**　每个组件一个小写目录，图片和示例代码放在目录内。在上表加一行即可；同一组件的新参考也可以追加一行。图片使用相对路径，随项目一起保存。
