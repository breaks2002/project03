# HTML 看板开发提示词模板（给 WorkBuddy / AI 用）

> 用途：让 WorkBuddy 或其他 AI 智能体为 PbiGateway 开发新的 HTML 看板页面。
> 使用方式：复制下面「提示词样板」整段发给 AI，把 `【需替换】` 标注的地方改成你的实际内容即可；其余部分建议保留不动。

---

## 一、使用前先准备 3 样东西

| 要准备什么 | 怎么拿 |
|---|---|
| 1. 页面名 | 自己想，必须小写字母/数字/`_`/`-`，如 `quality`、`hr-board`；文件名 = 页面名 + `.html` |
| 2. 模型里的度量值清单 | 登录网关后访问 `http://127.0.0.1:5090/schema?pbi=经营模型&table=指标库&expressions=true`；或在管理后台「页面与模型 → 选择度量值」里看；或复制 `config.json` 的 `semantic` 部分 |
| 3. 页面需求 | 给谁看、要哪些 KPI/图表/切片器、要不要图表联动 |

> 让 AI 先读现有 `www/pages/finance.html`、`www/pages/sales.html` 再动手，风格和接口用法最稳。

---

## 二、提示词样板（复制这段）

```text
请为 PbiGateway 开发一个看板页面，文件保存为：
【需替换：保存路径，如 E:\MY AI\workbuddy\PBI\self\PbiGateway\www\pages\quality.html】
（单文件自包含：CSS/JS 内联，不引任何外部 CDN/库；页面名取自文件名：【需替换：页面名，如 quality】）

【背景】
- 页面由网关 PbiGateway.exe（端口 5090）托管在 /pages/【页面名】，只能通过网关访问，不能 file:// 双击打开。
- HTML 只和网关说话，不直连模型；网关负责登录会话、权限、模型绑定、度量值预检、DAX 执行。
- 参考现有页面：www/pages/finance.html、sales.html（结构、样式、错误处理、切片器/联动写法照抄）。

【必须遵守的接口约定】
1. 同源相对路径，不写死域名/端口/模型名/度量值名：
   GET  /api/me                                  → 当前用户 {username, displayName, roleTitle, allowCustomDax}
   GET  /api/instances                           → 可用模型别名 [{name}]
   GET  /api/pageinfo?name=【页面名】            → {title, model(绑定模型或null), measures[], templates[]}
   GET  /api/preflight?page=【页面名】&pbi=<别名> → {ok, required, missing[]}
   POST /api/query  body:{pbi, dax, max_rows}    → {columns, rows, truncated, execution_time_ms}
   401 时跳 /login?next=<当前路径>；truncated=true 要在页面提示。
2. 页面名从 location.pathname 推导；若 /api/pageinfo 返回 model，则下拉框锁定该模型并禁用；model 为空才允许切换。
3. 加载顺序：/api/me → /api/instances → /api/pageinfo → /api/preflight（missing 非空则红字提示并中止查询）→ 再查数据。
4. 切片器：选项用 EVALUATE VALUES('表'[列]) ORDER BY ... 取（自动受 RLS 约束）；
   选中值拼成 TREATAS({"值1","值2"}, '表'[列]) 放进 CALCULATETABLE(ROW(...), ...) 或 SUMMARIZECOLUMNS(维度列, 过滤, "别名",[度量值])。
   字符串里的双引号要转义为 ""。
5. 只允许使用下面清单里的度量值和维度，不得自造指标或表名。

【模型事实】
模型别名：【需替换：如 经营模型（实例 Model）】
可用度量值（id / 中文名 / 口径 / 格式）：
【需替换：粘贴你的度量值清单，例如：
- KPI.Sales 销售额 订单行销售额合计 money
- KPI.Profit 利润 订单行利润合计 money
- KPI.Profit% 利润率 利润/销售额 pct
- KPI.Qty 销量 订单数量合计 int
- 客单价 销售额/销量 decimal】
可用维度：
【需替换：粘贴你的维度清单，例如：
年份 '日期'[年份名称]、地区 '地理位置'[地区]、产品类别 '产品'[产品类别]、
客户类型 '客户'[客户类型]、销售经理 '销售经理'[销售经理]、产品 '产品'[产品名称]】

【页面需求】
- 标题：【需替换：如 质量看板】
- 顶部栏：标题、当前用户、模型下拉、状态灯、刷新按钮、返回我的看板（/home）。
- 切片器：【需替换：如 年份、地区、产品类别（多选 chips + 重置）】
- KPI 卡：【需替换：如 销售额、销量、客单价、客户数】
- 图表：【需替换：如 年度销售额趋势（SVG 折线）、地区销售（横向条形）、产品类别占比（SVG 环图）】
- 交互：【需替换：如 点图表元素联动筛选，选中高亮其余变淡；是否要年/月下钻】
- 自动刷新：【需替换：如 60 秒】；加载中半透明；失败显示错误原因。
- 风格：【需替换：主色/风格，如 现代卡片式、主色 #1677ff、响应式】

【交付】
1. 写出完整【页面名】.html 到指定路径；
2. 列出页面实际引用到的度量值清单（我会去后台「页面与模型 → 从页面提取」核对）；
3. 说明需要我在后台勾给哪些角色。
```

---

## 三、哪些地方需要改（对照表）

| 位置 | 标记 | 改成什么 | 不改会怎样 |
|---|---|---|---|
| 保存路径 / 页面名 | `【需替换：保存路径…】`、`【需替换：页面名…】` | 你的 `www\pages\<name>.html` 与 `<name>`（小写字母/数字/`_`/`-`） | 中文或大写文件名网关不识别 |
| 模型别名 | `【需替换：如 经营模型】` | 后台「模型别名」里的业务别名 | 预检/查询找不到模型 |
| 度量值清单 | `【需替换：粘贴你的度量值清单】` | 模型里真实存在的度量值 id + 中文名 + 口径 + 格式 | AI 可能编造指标，预检不通过 |
| 维度清单 | `【需替换：粘贴你的维度清单】` | 模型里真实的 `'表'[列]` | 切片器/分组查询报错 |
| 页面需求 | `【需替换：标题/切片器/KPI/图表/交互/刷新/风格】` | 按业务写清楚 | AI 自由发挥，样式或内容偏离预期 |
| 交付说明 | 不用改 | — | — |

> 「接口约定」和「背景」两段建议原样保留，这是网关的硬约定。

---

## 四、AI 交付后，你要做的 4 步

1. **放文件**：确认 `<name>.html` 已在 `www\pages\`（发布版在 `publish\www\pages\`）。
2. **后台配置页面**：管理后台 →「页面与模型」找到该页 → 填标题、选绑定模型、点「**从页面提取**」核对度量值（或手动「选择」）→ 保存。
3. **后台授权**：管理后台 →「角色与页面」把该页勾给对应角色。
4. **验收**：用对应角色登录 `http://127.0.0.1:5090/pages/<name>`：
   - 未授权角色访问应 403；
   - 页面正常加载、切片器/联动/下钻符合需求；
   - 如需 **AI 智能问数** 支持该页：到「语义与 AI」补上新用到的指标/维度（否则 AI 看不到它们）。

---

## 五、最小验收清单

- [ ] 页面通过网关 URL 打开正常（不是 file://）
- [ ] 页面里没有写死 `127.0.0.1`、`5090`、模型名、度量值名
- [ ] 未登录跳登录页；未授权角色 403
- [ ] `/api/preflight` 缺指标时有明确提示并中止查询
- [ ] 切片器/图表联动改变数据，且与切片器 chips 同步
- [ ] 返回 `truncated=true` 时有提示
- [ ] 页面内没有 API Key、没有 `roles/customData` 请求参数

---

## 六、已填好的示例（质量看板，可直接照抄改）

```text
请为 PbiGateway 开发一个看板页面，文件保存为：
E:\MY AI\workbuddy\PBI\self\PbiGateway\www\pages\quality.html
（单文件自包含：CSS/JS 内联，不引任何外部 CDN/库；页面名 quality）

【背景】
- 页面由网关 PbiGateway.exe（端口 5090）托管在 /pages/quality，只能通过网关访问，不能 file:// 双击打开。
- HTML 只和网关说话，不直连模型；网关负责登录会话、权限、模型绑定、度量值预检、DAX 执行。
- 参考现有页面：www/pages/finance.html、sales.html。

【必须遵守的接口约定】
1. 同源相对路径，不写死域名/端口/模型名/度量值名：
   GET /api/me → {username, displayName, roleTitle, allowCustomDax}
   GET /api/instances → [{name}]
   GET /api/pageinfo?name=quality → {title, model, measures[], templates[]}
   GET /api/preflight?page=quality&pbi=<别名> → {ok, required, missing[]}
   POST /api/query body:{pbi, dax, max_rows} → {columns, rows, truncated, execution_time_ms}
   401 跳 /login?next=<当前路径>；truncated=true 要提示。
2. 页面名从 location.pathname 推导；pageinfo.model 有值时锁定模型下拉；为空才允许切换。
3. 加载顺序：/api/me → /api/instances → /api/pageinfo → /api/preflight（缺指标提示并中止）→ 查数据。
4. 切片器选项用 EVALUATE VALUES('表'[列]) 取；筛选用 TREATAS({...}, '表'[列]) 拼进 CALCULATETABLE/SUMMARIZECOLUMNS。
5. 只允许使用下面清单里的度量值和维度。

【模型事实】
模型别名：经营模型
可用度量值：
- KPI.Sales 销售额 订单行销售额合计 money
- KPI.Qty 销量 订单数量合计 int
- 客单价 销售额/销量 decimal
- 客户数 去重客户数 int
可用维度：年份 '日期'[年份名称]、地区 '地理位置'[地区]、产品类别 '产品'[产品类别]

【页面需求】
- 标题「质量看板」；顶部栏：标题、当前用户、模型下拉、状态灯、刷新、返回我的看板。
- 切片器：年份、地区、产品类别（多选 chips + 重置）。
- KPI 卡：销售额、销量、客单价、客户数。
- 图表：年度销售额趋势（SVG 折线）、地区销售（横向条形）、产品类别占比（SVG 环图）。
- 点图表元素联动筛选，选中高亮、其余变淡。
- 60 秒自动刷新；加载中半透明；失败显示原因。
- 风格：现代卡片式，主色 #1677ff，响应式。

【交付】
1. 写出完整 quality.html 到指定路径；
2. 列出页面实际引用到的度量值清单；
3. 说明需要勾给哪些角色。
```
