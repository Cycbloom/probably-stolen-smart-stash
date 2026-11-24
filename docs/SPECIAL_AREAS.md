# 特殊位置规则核对（0.5.0）

核对对象为本机 0.46D 的 Assembly-CSharp.dll，通过 Cecil 检查游戏原生方法，不分发反编译代码。以下为实现依据。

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

本轮只收集一次原始来源，按 Remaining 记录尚未搬走的单位，收入目标的单位不重新进入来源；剩余成品锁定在原分区，避免回搬。两个区的已有类别限制、排除、区域暂停和全局保护继续生效；“普通收纳”模式关闭自动增值筛选。没有新增后台定时出货或夜间搬运钩子。

## 售货机

- GetVendingInventory 本身只是调用 MachineHelper.GetBodyStorage(item, 1)，不会验证父物品是否是售货机。识别必须同时要求 VENDING_MACHINE_TAG，避免把冰箱等其它机器误认。
- GetVendingPrice 读取原生 GetCurrentValue，实际放入由 GraphUtils.TryAcceptAll 及游戏原生接收回调检查，包括售货黑名单、拥有权、违禁品、容器及机器限制。
- 本次保留已有收益排序分数和同类数量上限算法；分数是补货启发式，不是承诺成交概率或实际利润。游戏 GetSaleChance 还含价格曲线等因素。
- 售货机只有一套随存档保存的低/高系数上限、绝对分数及相对分数下界，专用页面与游戏模组设置读写相同数据；不存在逐台覆盖，补货开关仍优先。这些参数不改变游戏售价。
- 成品出货前通过 MachineHelper.CanPower 只读检查当前电源能否承担原生机器耗电；实际搬运前再检查一次，不调用 DrawPowerSource 或其它耗电 API。

## 验证边界

自动检查使用游戏原生资格方法和托管对象，不读取存档，不启动游戏。覆盖冷藏、冷冻、烈酒、拒收、所有权、两个区共享冷藏效果、成品特性资格、先取成品再补料、满仓/缺电/排除/上限/分数阻止出货、全局保护和售货机共享上限调整。预览不重建原生取货后的格子与堆叠，在这种补料情况下标为保守估计、以实际执行为准。原生窗口布局、参数保存与读取、真实堆叠搬运、供电和过夜结算仍需在游戏内验收。
