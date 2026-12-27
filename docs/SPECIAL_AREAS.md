# 特殊位置规则核对

## 0.9.27 专用补料

- 原版鉴定界面按 BERRY_CONDITION_INT 判定正常果（0 或 1）和较小果（2）。使用鉴定图像的分类，开关不显示分值。酿酒机分拣后的三个果区不参与搬运。储水区按酿酒模组规则识别有液体、未在酿酒的容器。
- 两种中型废旧机器共用尺寸 1，按原版 spritePath 区分。未知中型外观只在两个中型选项都开启时允许。熔炉可识别压缩材料和工坊接口声明的成包材料，最终由机器决定是否能放入。
- 工坊独立包装窗口按 artisan_workshop_pack_grid 识别。仅有一种内容时按物品编号共用权限，窗口不允许自动取出。打开包装后可先补料再送入熔炉。不会直接改写封装数据。旧版实体容器按工坊接口提供的主原料补入。
- 专用输入仍须开启放入。旧收纳条件、排除、锁定、固定和保护列表继续生效。卢的剧情箱以及嵌套区域强制禁止存取，优先于下文通用预设。

核对对象为本机 0.46D 的 Assembly-CSharp.dll，通过 Cecil 检查游戏原生方法，不分发反编译代码。以下为实现依据。

## 独立动作授权

所有位置以独立的允许放入/允许拿出动作参与。未保存过动作选择时，智能冰箱两个分区同时允许补料和出成品，售货机只允许放入，原生 output 产物区和识别卡已解锁的物资箱只允许拿出；其它位置两个动作都关闭。自定义收纳模式冰箱不套用智能预设。

动作选择保存在单独的 access 键下。存在已保存值时始终按已保存值处理，包括两个动作明确关闭；损坏值保持关闭。只有键完全不存在时才使用预设，不在读取预设时写回存档，也不把旧 Input/Output、类别或旧暂停列表转换为动作选择。两个开关仍可独立修改，嵌套位置分别识别，普通内部容器不会跟随上层开启。

冰箱需要完整补料和成品出货流程时，两个动作同时开启。只开拿出时仍保留未被售货机需要的成品与未加工库存；只开放入时其库存不会进入来源快照。售货机只有允许放入后才成为补货去向，库存拿出与机器工作输入仍按原生安全策略禁用。实际搬运前重新校验源位置的拿出权限和目标位置的放入权限。

## 识别卡物资箱

LockHelper.InitLockedContainerItem 设置 LOCKED_CONTAINER_TAG、LOCK_ID、LOCK_STATUS 和 SUPPLY_CRATE 类别。UnlockContainer 将 LOCK_STATUS 设为 false、移除 SUPPLY_CRATE 类别并解锁内容窗口，但保留锁标记与原锁类型，因此不能用开箱后的 SUPPLY_CRATE 类别识别。ContainerItemDirectory 的安保、工程、医疗、证物和服务物资箱均通过该路径创建。

只为 LOCK_ID_SEC、LOCK_ID_COMMAND、LOCK_ID_MED、LOCK_ID_SUP、LOCK_ID_SER、LOCK_ID_SCI、LOCK_ID_ENG 识别卡锁、实际内容窗口直接指向的库存提供默认拿出；还须通过所有权、窗口、原生库存及上层锁状态的 Accessible 检查。其它包装锁和普通嵌套收纳不会跟随启用。读取时即时判断，支持已有已解锁箱子，不调用解锁或开箱回调，不消耗识别卡。

显式动作配置始终优先。不默认开放入、也不改变原生接收规则，箱体继续作为容器保护；没有目标或容量不足时原路保留剩余物资。上述状态转换与动作保存通过内存托管对象检查，真实开箱和搬运仍需实机验收。

## 冰箱

- 以父物品 FRIDGE_TAG 和 MachineFridge.GetChillZone / GetFreezeZone 返回对象的引用识别分区，不依赖本地化名称或存档容器序号。
- 原生 MayZoneAcceptItem 先检查物品拥有权，再拒绝机器、储物容器和 wine_bottle；单纯可以放进去，不代表能获得价值加成。
- IsChillable 对 BREVAGE、WATER_RATION 或精确 ID bottled_water_premium 返回真。
- IsFreezable 目前仅对 beis_icecream 返回真；IsSpirit 目前仅对 nudka 返回真。
- 原生 Fridge 的周期回调合并两个区的物品，对其中 IsChillable 的物品调用 ChillItem。它另对冷藏区的烈酒调用 ChillItem，对冷冻区的冰淇淋调用 FreezeItem、烈酒调用 IceColdItem。
- CHILLED_VALUE_BONUS 为 20，FROZEN_VALUE_BONUS 与 ICE_COLD_VALUE_BONUS 为 25，分别对应 chilled、frozen、iceCold 特性。冷藏和冰镇烈酒会替换彼此的对应特性，不叠加。
- 周期回调先 TryDrawCyclePower，再施加特性；HandleColdFeatureExpiry 依赖维护标记移除失效冷藏特性。它们不是永远保留的归仓标签。
- PlayerStore.EndNight 先 ClearColdMarkers，再运行机器周期回调（其中包含售货机出售），最后 HandleColdFeatureExpiry。已加工物品白天取出后，下一次夜间售货机出售时仍可计入有效特性；未卖出且没有重新维护的特性在该次结算末尾移除。不存在从取出时起计算的 24 小时倒计时。
- 液体容器的实时降温是另一条逻辑；仅能降温而没有上述价值特性资格的容器，不进入默认增值归仓范围。

Smart Stash 只调用上述只读的资格方法，并检查原生接收条件。它不调用 ChillItem、FreezeItem、IceColdItem、TryDrawCyclePower 或特性失效处理，不直接改变物品状态。

按 Tab 时先处理成品出货：只有当前存在且未禁用、价值修正大于零的对应特性才算加工完成。冷藏区要求 chilled；冷冻区冰淇淋要求 frozen、烈酒要求 iceCold，普通饮料要求 chilled。纯资格、纯维护标记和已失效特性均不算完成。

成品只交给当前电力充足、能实际接收的售货机，遵守同类上限、收益下界、类别限制和排除。未取出的合规冰箱成品保留原位，不为了出货先搬到中转位置。然后给待加工物品安排冰箱空间：加成更高、可用分区更少的先安排；同样加成优先冷藏区，保留冷冻空间。空间受原生形状与堆叠限制，取走两件不保证空出两个格子。

本轮只收集一次获准拿出的原始来源，按 Remaining 记录尚未搬走的单位，收入目标的单位不重新进入来源；剩余成品锁定在原分区，避免回搬。两个区的动作授权、已有类别限制、排除和全局保护继续生效；“普通收纳”模式关闭自动增值筛选。没有新增后台定时出货或夜间搬运钩子。

## 售货机

- GetVendingInventory 本身只是调用 MachineHelper.GetBodyStorage(item, 1)，不会验证父物品是否是售货机；原生 VendingMachine 创建流程也不设置 VENDING_MACHINE_TAG。改为对照 EmporiumEntry.Instance.vendingMachineElement.childItem 与该物品 GetVendingInventory 的实际引用，既能识别原生售货机，也不会把冰箱同位置格子或其它售货机槽位误认。
- GetVendingPrice 读取原生 GetCurrentValue，实际放入由 GraphUtils.TryAcceptAll 及游戏原生接收回调检查，包括售货黑名单、拥有权、违禁品、容器及机器限制。
- 本次保留已有收益排序分数和同类数量上限算法；分数是补货启发式，不是承诺成交概率或实际利润。游戏 GetSaleChance 还含价格曲线等因素。
- 售货机只有一套随存档保存的低/高系数上限、绝对分数及相对分数下界，专用页面与游戏模组设置读写相同数据；不存在逐台覆盖，补货开关仍优先。这些参数不改变游戏售价。
- 成品出货前通过 MachineHelper.CanPower 只读检查当前电源能否承担原生机器耗电；实际搬运前再检查一次，不调用 DrawPowerSource 或其它耗电 API。

## 机器加工与菜单兼容

MachineFurnace.CreateMachineInventoryWindow 使用原生 MachineryPanel.role 标记 module、input、output 分区，实际库存可能包在 MachineryIntake 内。MachineAreas 通过公开 Panels 与 CollectStorage 对照实际库存引用，使用 input/output 角色识别，不再仅以 IsInsertLocked 推断熔炉输出。原生工作输入和模组槽仍不作为普通取货位置。

WineHelper.InitWineBottle 创建的酿造原料格使用 ingredients 角色，接受 WINE_INGREDIENT_TAG 或 WINE_YEAST_TAG；容器本身为 HOUSEHOLD_GOOD，不是 MACHINE。加工识别同时支持 input 与 ingredients，不能仅靠父物品机器大类判断；工作输入的拿出保护同样覆盖酿造格。

已明确授权放入的加工原料区先尝试接收，再处理普通售货与收纳；未设置类别时自动按原生规则筛选，已有类别限制和排除仍保留。普通日用品区已经匹配不阻止向加工区补料，但源日用品区仍须允许拿出。满仓或拒收后才进入普通收纳，不把本机输出回灌本机输入，另一台已启用机器可以接收。自动补料不调用开始发酵或其它机器启动回调。

核对本机 SmartInventoryArrange.NativeSmartMenu.IsCurrent 后发现其依赖 PixelWindow.childElement 与自己的菜单根对象相同。归仓菜单不再替换根对象或包裹原网格，而是事务性扩充既有网格的行数组，使用原生 AttachPos 加入自己的按钮，重开前仅移除该按钮及末尾空槽；原有行与点击引用不变。新行复制原生按钮内边距，并沿用行高、宽度与网格间距。此兼容修复已通过原生托管网格数据检查，实际鼠标点击与视觉间距尚未实机复查。

## 第三方背包设施与原生内嵌窗口

核对 Workshop 3832013611 的 BackpackSlotMod 1.7.5：挂钩通过独立 backpackRackInv 槽存放背包，背包仍保留自身 uniqueId、内容窗口与 parentInventory 链；模组向 EmporiumEntry.GetAllItems、GetAllOwnedItems 及 PlayerStore.FindAllItem 追加设施内物品。用户确认同一个已允许拿出的包取下可归仓、挂上不搬，0.8.3 的反馈明确为来源上锁或无法访问。

根因：挂钩创建 GameSlotInventory(3, 3, stealUI: true, isUIDown: false)。原生 GameSlotInventory.UncheckedAccept 把背包 contentWindow.childElement 保存在 stolenUI、迁移渲染父级，然后调用原窗口 Lock；Expel 时恢复并 Unlock。这是防止原独立窗口重复打开的显示状态，不表示内嵌库存禁止操作。0.8.3 的 Accessible 无条件拒绝 isLocked 窗口，因此误拦截。

0.8.4 只在背包标签成立、parentInventory 为 stealUI 槽、slot.childItem 仍是该包、原窗口 childElement 确实出现在 slot.children 中时识别内嵌状态。使用原生公开存储图确认引用，不反射 stolenUI、不绑定第三方 DLL，不调用 Unlock 或改写锁字段。存在真实 LOCK_STATUS=true 或非空 LOCK_TYPE 时不使用此例外；源/目标库存锁、上层锁及所有权检查也原样保留。非背包容器不获得此例外。

店内查询合并保留，背包 ID 与两个动作授权不变，挂钩与背包本体不搬走。新增回归在托管对象设置原生相同窗口锁与内容引用，验证旧检查失败、修复后允许访问及真实锁仍阻止；实际堆叠搬运仍待游戏内复测。

## 验证范围

自动检查使用游戏原生资格方法和托管对象，不读取存档，不启动游戏。覆盖冷藏、冷冻、烈酒、拒收、所有权、两个区共享冷藏效果、成品特性资格、先取成品再补料、满仓/缺电/排除/上限/分数阻止出货、全局保护、售货机共享上限调整及日用品酵母优先补料。动作保存通过临时内存 PlayerStore 调用原生 ModHelper 验证，结束恢复单例，不触碰真实存档。预览不重建原生取货后的格子与堆叠，在这种补料情况下标为保守估计、以实际执行为准。原生窗口布局、点击开关、真实存档重开、堆叠搬运、供电和过夜结算仍需在游戏内验收。
