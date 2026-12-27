# 智能归仓与上货 Smart Stash & Stock 0.9.29

**分别允许放入、允许拿出，再指定收纳类别，具体搬运自动决定。** 专用区域提供初始预设，普通箱柜保持手动选择，不用设置路线或优先级。

源码以 [MIT 许可](LICENSE) 开放。[版本下载](https://github.com/Cycbloom/probably-stolen-smart-stash/releases) · [问题与翻译反馈](https://github.com/Cycbloom/probably-stolen-smart-stash/issues)

## 快捷键

在游戏设置的「按键设置」里分别修改「一键归仓」「打开归仓与上货设置」「顾客上货」，然后点击「应用」。默认键分别为 Tab、`` ` ``（通常在 Esc 下方、数字 1 左边）和 R。快捷键保存在本机模组配置里，跨存档共用，更新模组也会继续读取。模组设置的「快捷键」栏可以查看当前绑定。

## 安装与语言

将发布包解压到游戏的 Mods 目录，在模组菜单启用「智能归仓与上货 / Smart Stash & Stock」后重启。当前自动验证所用的游戏版本为 1.0.1.4（清单声明兼容 `1.0.1` 系列）。工坊订阅用户应把手动安装的同名目录移出 Mods，以便加载订阅版。无前置依赖。

界面完整支持简体中文和英文。德语、西班牙语、法语、意大利语、日语、韩语、波兰语、巴西葡萄牙语、俄语提供常用界面和操作标签，缺少的文本回退到英文。

新点选条件使用物品 ID，可以跨语言匹配。旧版按完整名称保存的规则继续按原方式读取。如在切换语言后有旧规则失效，可删除对应旧条目并重新点选。

## 用法

1. 鼠标指向一个箱子或储藏区域，按 **`` ` `` 键** 打开设置。
2. 分别设置「允许放入」「允许拿出」。两个开关独立、不互斥，可以同时开启；未手动设置过的专用区域使用下表预设。
3. 允许放入后，勾选日用品、食物饮料、药品医疗、材料等类别，支持多选；主类别会勾选其整组具体标签。
4. 有几种东西不想放这里，在右边点「点选要排除的物品」，再点游戏中的物品。右键结束。
5. 按 **Tab** 或「整理全部」，在明确允许的动作范围内自动归类。

没有指向区域时，反引号打开储藏区总览。普通整理菜单里的配置入口也可使用。

| 未设置过的位置 | 允许放入 | 允许拿出 |
|---|---|---|
| 智能冰箱冷藏区、冷冻区 | 开 | 开 |
| 售货机售货区 | 开 | 关 |
| 机器产物输出区 | 关 | 开 |
| 识别卡已解锁的物资箱 | 关 | 开 |
| 普通箱柜、柜台、随身库存、机器原料区、模组槽和电池槽 | 关 | 关 |

两个动作各自保存，与类别选择独立。**手动设置始终优先，包括手动关闭两个开关。** 初始预设只用于从未保存过动作选择的位置；旧配置损坏时保持关闭，不用预设重新开启。关闭智能增值模式的自定义冰箱不套用智能冰箱预设。嵌套容器和不同分区分别识别，上层开启不会自动开启普通内部容器。

用识别卡打开物资箱后，无需再开启拿出开关，按 Tab 即可把箱内物品送往已允许放入的合适区域。未解锁、仍被窗口或上层容器锁住、非己方的内容不会搬运；没有合适位置或放不下的物品留在箱内。只默认允许拿出，不自动往物资箱补货，箱子本体也不搬走；手动关闭拿出后保持关闭。

店内扫描合并游戏「全部物品」与「自有物品」查询，补充第三方设施提供的库存，例如背包挂钩中的包。背包内部仍按自身物品 ID 保存配置，挂上和取下不更换设置，也不因此自动开启拿出。区域设置中的「上次整理」显示该区是否进入扫描、是否作为拿出来源，以及未移出的保护或接收原因。

挂钩使用原生内嵌背包界面时，游戏会锁住背包原来的独立窗口以防重复打开。0.8.4 区分这种显示锁与真实容器锁：确认该背包的内容确实由当前内嵌槽承接后，按背包自身两个动作设置取放。不会解锁或改写原窗口；物资箱锁、机械/电子锁、库存锁、外层锁和所有权限制仍生效。

允许放入时左边选类别、右边看排除物品。选中的类别有勾选和颜色；排除物品显示为图标/名称块，点击可移除。关闭放入保留原有类别和排除配置。

点选指定及排除物品均按物品 ID 精确匹配。旧的名称条件继续按完整显示名称匹配，已有的描述筛选和物品 ID 条件继续生效。

点「展开具体标签」可查看每个主类别包含的标签，逐项调整。主类别显示已选数/总数：全部选中为绿色勾选，部分选中为黄色「部分」。点击部分选中的主类别补全整组，再点全部选中的主类别取消整组；其它主类别和排除项保留。旧配置按原来的具体标签显示，不自动扩大接收范围。

日用品（HOUSEHOLD_GOOD）与储藏容器（STORAGE）为两个独立主类别，选择日用品不包含储藏容器；旧的具体标签选择原样保留。文档与门禁卡为两个独立主类别；护甲和安防用品（SECURITY_SUPPLY）归入武器弹药。模组主类别包含通用模组（MODULE）、节点（NODE）、水培模组、警报模组、打印机模组和蒸发器模组；「可改装」是物品属性标签，不随模组类别一并勾选。

## 自动整理的规则

- 专用区域按初始预设允许对应动作；主库存、柜台、外出库存和普通收纳仍需手动允许，设置类别不会改变两个动作。
- 只从允许拿出的位置找货，只向允许放入且有合适用途的位置放货。只开了放入的储藏区不会被抽取，也不会自动移出错放物品。
- 指向捕鼠夹本体或诱饵槽，按设置键打开「启用自动补奶酪」。按 Tab 时，每个已启用的空夹从允许拿出的区域取 1 份加工奶酪，优先于同名单品仓、冷藏和售货机。仍遵守固定、保护和排除规则。允许拿出捕获物可单独开启。
- 拆解机、熔炉、酿酒机、充电仓和充电器的输入区有专用设置。开启「允许放入」后，按实际品相、电量或配方筛选。旧的类别限制仍生效，可在专用设置中清除。卢的玩具箱和内部物品始终不参与整理。
- 打开匠作工坊的材料包装，指向包装格按设置键，开启放入。保留至少一件同种材料并保持窗口打开，按 Tab 优先补入同类散料。打开多个同种包装时共用开关。封装的内容和容量由匠作工坊管理。
- Tab 先按芯片补足配方缺口，再补已启用的专用输入区，最后按指定物品、具体标签、大类别、无限制自动接收、其它杂物的顺序分配。勾选一整组标签算大类。金属锭同时匹配材料和精炼材料。排除项始终生效。
- 3D 打印机未插芯片、可编程芯片未选配方或配方没有原料时，自动补料暂停。关闭比例控制后也只接收当前配方所需原料，此时不再限制份数和比例。
- 日用品区允许拿出时，在酿酒仓指定酒瓶即可吸收酒瓶。要让酿造原料格从日用品区取酵母，请明确指定酵母。只开启自动接收的机器不会抽走已按大类存放的原料。
- 机器产物输出区可独立允许拿出，不再要求它必须禁止放入；模块槽和工作输入区仍不自动抽空。产物不会回灌到同一台机器的输入区，可以供给另一台已启用的加工机器。
- 已在同级区域的物品保持原位。待分配物品在同一级先尝试加工和冷藏，再尝试售货机，最后尝试普通仓库。同级仓库优先合并同种物品。机器拒收、已达上限或空间不足时继续尝试其它目标。
- 「其它杂物」接收没有其它去处的散放物品。已经归类的物品只会移向更精确的区域。按 R 为当前顾客上货时，同等风险下优先选择柜台明确指定的商品，优先从匹配较宽泛的区域取货。
- 工作中的机器输入、售货机库存仍不自动抽取；不支持的拿出动作在界面禁用。机器输出格也需要明确允许拿出。
- 非己方、固定物品、上锁内容和收纳容器本体不会搬走；当前场景外的库存不访问。
- 两个动作都关闭即不参与。「随身物品保护」让某种物品不被自动收走；只保护某一件时使用游戏固定标记。

允许售货机放入后，按收益和同类上限补货，设置入口为 设置 → 模组 → 智能归仓与上货 · 售货机补货。低/高系数同类上限默认1/2，0表示不限；绝对与相对收益下界默认关闭。已有存货计入上限，售货机不会被反向清空。

## 顾客上货

顾客正在买货且交易平板打开时，单按 R 从允许拿出的普通储藏区往后柜台上货，预算按当前报价计算。快速连按两下 R（约 0.28 秒内）尝试小额抹零；两次按键隔开时，仍是两次普通上货。已有柜台物品计入预算和格子。成交仍由玩家在原版平板确认。买水顾客按各自的原版收购条件判断水质。

主动给顾客的折扣只影响实际报价和预算，不会触发事件跌价阈值，也不会抵消事件涨价优先级。估价沿用游戏计价阶段，市场涨跌与零售加价先相加，再应用主动折扣，最后取整。例如原价 12、市场上涨 10%、顾客享八折时，最终报价为 11。

后柜台默认启用「上层区顾客：赝品烟自动贴正品标签」。按 R 自动上货时，对单包赝品烟试用原版正品标签，按新标签判断需求、识破能力和价格。顾客能识破时跳过该包。只有成功摆上柜台的烟保留新标签，即使随后取消交易，标签也不会自动还原。烟的真实品质保持不变。可在后柜台设置中关闭，按存档保存。

先模拟柜台空间和堆叠，再按实际柜台报价复核。上货支持普通出售和提供折扣，估价包含当前市场事件、上层区小费和多样化加价。「种类多样」时排除顾客已买或已在柜台的相同物品 ID。柜台装不下时，可先卖这一趟，之后按 R 按当前剩余预算继续。「自动计算抹零上限」默认开启，按当前预算的 5% 向下取整，最低 1、最高 10 信用点。关闭自动后使用「手动抹零上限」，填 0 则双按 R 也不抹零。重新开启自动会保留手动值，方便以后切回。

鼠标指向后柜台并按反引号，或在智能归仓与上货窗口点击底部「顾客上货」，即可打开同一个柜台设置页。「允许上货」控制 R，「允许拿出」允许 Tab 把剩货收回设置好的仓库。Tab 始终跳过后柜台作为存放目标。

没有保存过筛选规则的后柜台默认按顾客需求上货。玩家可以调整类别、具体标签、指定物品和排除规则。清空允许项后恢复按顾客需求上货，排除项始终优先。已有的柜台规则继续沿用。已完成冷藏或冷冻的货物会优先考虑。旧版明确设为「不上架」的物品和标签会迁入柜台排除列表。

在后柜台详情右侧点击「点选要排除的物品」，会打开跨存档排除清单并开始点选。直接点击柜台或仓库里的物品即可加入，点击清单条目可移除。跨存档清单初始排除未酿成的酒瓶、高级涡轮增压器、酵母生物反应器和能提高交易收益的香水。清单还默认排除「超科技物品」，可整体移除或重新开启。酒瓶规则按原版状态判断，空瓶和发酵中的酒默认保留，成品酒也可点选为另一条排除。成品酒默认按顾客需求和预算上货。移除后会记住选择。已有的单品排除继续显示在「仅当前存档的物品排除」下。按类别排除继续跟随存档。

柜台设置页继续提供犯罪度和抹零上限。犯罪度和抹零选项在模组设置的「顾客上货」栏也可编辑，载入存档时共享该存档的设置，未载入时编辑默认值。按 Enter 或离开输入框保存。默认 0，跳过违禁品和赃物。大于 0 时，用治安部记录当前违法金额和柜台上待售物品的预计涉案金额判断。清白货优先，只有还填不满预算时才考虑违禁品，最后考虑赃物。上柜后的报价也会复核。该上限用于 R 自动补货的违禁品和赃物估算；手动交易仍由玩家控制。

Press R with the trade tablet open to stock within the buyer’s current budget. Press R twice quickly to allow a small round-down. Separate presses are normal stocking requests. Confirm the sale yourself, then press R again to fill the next load if the buyer still has a budget.

The back counter’s Allow Stocking toggle controls R. Allow Taking Out lets Tab return leftovers to storage. A counter with no saved selection follows customer demand. Choose your own categories, tags, and specific items or clear the selection to restore this behavior. Exclusions always apply, and finished chilled and frozen goods get priority. Explicit Never Stock choices from the previous interface migrate to exclusions. Use Pick Items to Exclude in the back counter’s settings to open the shared list and pick goods directly from the counter or storage. Shared entries apply across saves on this PC. Unfinished Wine Bottles, Advanced Turbo Boosters, Yeast Bioreactors and trade-boosting perfumes are on the list by default and can be removed. Finished wine follows customer demand and budget by default, and can be picked as a separate exclusion.

## 匠作工坊打包机

启用匠作工坊后，打开打包机内容窗口，关闭该机的自动打包，再按归仓快捷键。智能归仓与上货从一个已允许拿出的普通储藏区补齐一包同种物品，按配方扣除机器里已有的数量。例如厕纸配方需要 6 件，机内已有 2 件时只补 4 件。数量不足或预计放不下时，本轮跳过该储藏区。根据形状和规格决定装量的配方以及消耗原料制作其他物品的配方仍手动投料。 [匠作工坊：打包机](https://steamcommunity.com/sharedfiles/filedetails/?id=3844812991)

点击匠作工坊的「打包」，成品出现后再按一次归仓快捷键。只尝试收走成品，优先放回允许放入的原储藏区；原区拒收、放不下或找不到时再按正常分类寻找其它普通储藏区。没有位置时成品留在机器里。打包机窗口关闭后，常规归仓忽略其所有格子；同时打开多台时使用最近聚焦的机器。

The packaging machine integration is optional. With its Packaging Machine window open and Auto Pack off, the sort key fills one fixed-count batch from one authorized storage area. Press Pack manually. Press the sort key again to collect output, prioritizing the original area if it allows Put In. Closed packing machines are excluded from ordinary sorting. [Artisan Workshop: Packaging Machine](https://steamcommunity.com/sharedfiles/filedetails/?id=3844812991)

## 售货机与冰箱

反引号指向售货机时，打开专用补货配置。按店内唯一售货机槽位及实际售货库存识别，不依赖原生未设置的专属标签。关闭允许放入时显示「补货暂停」，仍可调整专用参数；重新开启即恢复补货。开关保存后立即回读校验，并在下一帧更新界面，避免在原生开关事件内销毁控件。

售货机只使用一套随存档保存的同类上限及补货分数下界，与游戏模组设置中的售货机补货参数同步，不按机器另存配置。这些参数筛选补货，不改变游戏售价。右侧排除仍独立生效；类别限制是可选项，无需先选择大类别才能自动补货。货源区域须允许拿出。首次读取售货机设置时会把赌徒硬币、彩票、文档、门禁卡、超科技物品、酵母生物反应器和增收香水加入右侧排除列表，之后可以手动移除。

冰箱自动识别为冷藏区与冷冻区，默认只收游戏判定能获得加成的物品：饮料、配给水和指定瓶装水优先冷藏；指定冰淇淋只进冷冻区，Nudka 烈酒优先冷冻以取得更高加成。游戏也会对冷冻区内符合条件的饮料施加冷藏加成，因此专用冷冻物品安排好后，冷藏溢出的饮料可使用剩余冷冻空间。普通食品不会仅因 FOOD 标签就被放入冰箱。

冰箱正常的加工补货流程需要同时开启「允许放入（补料）」和「允许拿出（成品出货）」。每次按 Tab，先按售货机需求取成品，再往冰箱实际空出的空间补入待加工物品；多余成品和未加工的在库物品继续保冷等待。只开拿出时不补料，只开放入时不取库存，两个开关都关闭时完全不处理。每个原始物品单位本轮只会搬到一个去处，新收入的物品不在本轮再次取出。

每区可单独设置两个动作、排除，或关闭增值筛选改用普通类别收纳。加成由游戏在供电结算时产生，归仓本身不改写温度、特性或售价。出货和补料不会持续在后台执行，下一次按 Tab 才重新判断需求。代码核对记录见 `docs/SPECIAL_AREAS.md`。

## 升级

0.8.4 修复挂钩背包提示「来源上锁或无法访问」的访问误判。原生内嵌机制的窗口锁已在离线托管对象中重现，旧代码检查失败，修复后通过；真实搬运仍需在游戏内复测。

0.8.3 增加第三方设施库存的自有物品查询补充，并显示区域未搬原因；用户随后据此定位到来源访问检查，0.8.4 进一步修正内嵌窗口锁判断。

0.8.2 为已用识别卡解锁、且没有保存动作选择的物资箱默认开启拿出，放入仍关闭。已开过的箱子同样生效，不需要重新开箱；包含 0.8.1 的全部修复。

0.8.1 修复原生售货机误认普通收纳与专用补货未启用的问题，拆分日用品与储藏容器，补上酿造原料格的加工优先级。加工区可直接按游戏规则补料，已有类别限制、排除及两个动作的手动设置均保留。

0.8.0 增加上述专用区域初始预设。只对没有保存过动作选择的位置生效，已有手动设置原样保留；特别是曾经明确关闭的位置不会被重新打开。售货机全局补货开关、类别/排除与游戏原生限制继续生效。

0.7.0 修复右键菜单兼容：保留原菜单根节点和其它模组的按钮，仅追加并清理自己的菜单行，沿用原有行间距、宽度、高度与内边距。

0.6.0 引入独立动作开关，类别和排除配置继续保留。旧分类、旧来源和旧暂停列表不转换为动作授权；0.8.0 对未设置的位置使用专用预设。

0.2.0 的简单类别和排除配置继续保留。旧的复杂条件原样保存，界面显示「自定义分类（已保留）」；选择一个新用途时才替换接收条件。旧兜底转换为「其它杂物」。旧来源和路线设置不再要求用户维护，分类由模组自动决定。

数据仍按 v3 保存，模组 ID `local.smart_stash` 未变。兼容读取旧 One-Key Stash 存档规则，不修改其命名空间。请保持旧原版及两个伴随补丁停用，避免重复归仓。

## 开发与验证

`./build.ps1 -Check -Install` 编译、检查并安装。游戏运行时不会覆盖安装文件。编译目标 net472/x64，使用本机 Roslyn 和游戏自带的程序集/Mono。

`-UiSmoke` 是开发用的主菜单界面测试构建：反引号打开一份假数据界面，不进入存档、不保存配置、不移动物品。正式构建不包含该入口。

来源历史见 `docs/PROVENANCE.md`。本项目是独立实现，不分发原作者 DLL、框架或素材。

## English quick start

Extract the SmartStash folder to the game's Mods folder, enable Smart Stash & Stock in the Mods menu and restart. Point at storage and press `` ` `` (usually below Esc and to the left of 1), or press it without a target to see all areas. Set Put In and Take Out separately, select categories and press Tab to sort. Sort Storage, Open Stash & Stock Settings, and Stock Counter can each be rebound in Game Settings → Key Bindings. Apply to save them for all saves. Updates retain your bindings.

Existing settings carry forward. New picked item rules work across languages. If a legacy name rule stops matching after a language change, remove the rule and pick the item again. Smart Stash & Stock pauses transfers while One-Key Stash is enabled.

Offline checks used Steam open_beta 1.0.1.4. Full text is available in English and Simplified Chinese. Nine other game languages cover the main interface, including counter stocking, exclusions, vending and packaging controls. Some help and diagnostic text falls back to English.

## 从源码构建 / Build from source

在 Windows 上将此仓库放到游戏目录的 _moddev/SmartStash。需要 PowerShell 7、VS 2022 Build Tools（含 Roslyn C# 编译器）、.NET Framework 4.7.2 Targeting Pack，运行离线检查还需要 Python 3。在仓库根目录运行：

```powershell
./build.ps1 -Check
./workshop/Prepare-Workshop.ps1
```

The first command builds against your local game assemblies and runs offline checks. The second stages the Workshop package and manual-install ZIP under dist/workshop. See [testing notes](docs/TESTING.md) and [project provenance](docs/PROVENANCE.md). The repository and distribution use the game's own assemblies at runtime. The MIT license covers the mod's source code.
