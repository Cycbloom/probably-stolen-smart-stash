# 特殊位置规则核对（0.4.1）

核对对象为本机 0.46D 的 Assembly-CSharp.dll，通过 Cecil 检查游戏原生方法，不分发反编译代码。以下为实现依据。

## 冰箱

- 以父物品 FRIDGE_TAG 和 MachineFridge.GetChillZone / GetFreezeZone 返回对象的引用识别分区，不依赖本地化名称或存档容器序号。
- 原生 MayZoneAcceptItem 先检查物品拥有权，再拒绝机器、储物容器和 wine_bottle；单纯可以放进去，不代表能获得价值加成。
- IsChillable 对 BREVAGE、WATER_RATION 或精确 ID bottled_water_premium 返回真。
- IsFreezable 目前仅对 beis_icecream 返回真；IsSpirit 目前仅对 nudka 返回真。
- 原生 Fridge 的周期回调合并两个区的物品，对其中 IsChillable 的物品调用 ChillItem。它另对冷藏区的烈酒调用 ChillItem，对冷冻区的冰淇淋调用 FreezeItem、烈酒调用 IceColdItem。
- CHILLED_VALUE_BONUS 为 20，FROZEN_VALUE_BONUS 与 ICE_COLD_VALUE_BONUS 为 25，分别对应 chilled、frozen、iceCold 特性。冷藏和冰镇烈酒会替换彼此的对应特性，不叠加。
- 周期回调先 TryDrawCyclePower，再施加特性；HandleColdFeatureExpiry 依赖维护标记移除失效冷藏特性。它们不是永远保留的归仓标签。
- 液体容器的实时降温是另一条逻辑；仅能降温而没有上述价值特性资格的容器，不进入默认增值归仓范围。

Smart Stash 只调用上述只读的资格方法，并检查原生接收条件。它不调用 ChillItem、FreezeItem、IceColdItem、TryDrawCyclePower 或特性失效处理，不直接改变物品状态。

自动策略先为加成更高、可用分区更少的物品安排空间；同样加成优先冷藏区，保留冷冻空间。正确分区中的物品不被自动售货机阶段抽走。两个区的已有类别限制、排除、区域暂停和全局保护继续生效；“普通收纳”模式关闭自动增值筛选。

## 售货机

- GetVendingInventory 本身只是调用 MachineHelper.GetBodyStorage(item, 1)，不会验证父物品是否是售货机。识别必须同时要求 VENDING_MACHINE_TAG，避免把冰箱等其它机器误认。
- GetVendingPrice 读取原生 GetCurrentValue，实际放入由 GraphUtils.TryAcceptAll 及游戏原生接收回调检查，包括售货黑名单、拥有权、违禁品、容器及机器限制。
- 本次保留已有收益排序分数和同类数量上限算法；分数是补货启发式，不是承诺成交概率或实际利润。游戏 GetSaleChance 还含价格曲线等因素。
- 售货机只有一套随存档保存的低/高系数上限、绝对分数及相对分数下界，专用页面与游戏模组设置读写相同数据；不存在逐台覆盖，补货开关仍优先。这些参数不改变游戏售价。

## 验证边界

自动检查使用游戏原生资格方法和托管对象，不读取存档，不启动游戏。覆盖冷藏、冷冻、烈酒、拒收、所有权、两个区共享冷藏效果、分区满仓、排除、正确库存保留和售货机共享上限调整。原生窗口布局、参数保存与读取、真实供电和过夜结算仍需在游戏内验收。
