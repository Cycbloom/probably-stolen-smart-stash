# SmartStash 性能基准

## 复测

在模组开发目录使用 PowerShell 运行。基线为提交 `d67dad9` 的 0.9.26 普通构建。将新旧版放在同一台机器上，用相同的游戏依赖和脚本比较。基准使用游戏自带的 Mono 和模拟物品，不打开游戏，不读写玩家存档。

```powershell
./build.ps1 -Check
./tools/benchmark.ps1 -Baseline ./obj/baseline/SmartStash.dll -Rounds 3
```

省略 `-Baseline` 可只测本次构建。每轮启动独立的 Mono 进程，新旧版本交替先后执行。每个场景预热 5 次，计时 31 次。脚本在 `obj/bench` 保存逐轮结果，发现输出不同就报错。

## 测试范围

- 普通归仓覆盖 96 种物品 ID、大类、精确指定、排除和已归仓物品。混合分配另含打印机芯片配方、熔炉和售货机。使用生产代码的分配器和模拟容量，每个目标每种物品最多放 15 件。核对搬运件数及按顺序包含来源物品、目标、原因和数量的记录摘要。
- 顾客上货使用 80 个候选商品和 8 × 6 的游戏原生网格，在同一套模拟库存上调用实际报价规划方法。预算分别为 295、300、302，第三种允许抹零 10。额外 96 组固定种子用例改变价格、堆叠、物品尺寸、已上架金额、抹零额度、冷藏和多样性要求，逐项核对总价、选中的商品及数量。
- 计时包括方案生成和结果摘要，不含场景扫描、玩家操作、渲染或实际移动物品。离线耗时不能直接推算游戏帧率或快捷键到操作结束的总耗时。Mono 报告的 GC 次数仅作参考。

## 游戏内诊断

开发构建使用 `./build.ps1 -Check -Profile` 打开性能日志。普通构建不包含这些日志。整理完成时的 `[Perf]` 记录包含物品和目标数、搬运量、执行帧数、扫描耗时、分配与移动耗时、累计执行时间、单帧最长执行时间。计时剔除等待下一帧的间隔。顾客上货记录一次实际操作的执行时间。3 毫秒是分帧调度目标，单次原生调用可能超出这个时间。

## 本机测量结果

2026-12-27。下表对三轮各自的中位耗时和 P95 分别取中位数，单位为毫秒。耗时降幅按中位耗时计算。三轮全部通过 102 个场景的结果对照。

| 场景 | 原版 | 优化后 | 降幅 | 原版 P95 | 优化后 P95 |
|---|---:|---:|---:|---:|---:|
| 普通归仓 641 件 / 38 区 | 42.185 | 5.251 | 87.6% | 54.017 | 6.461 |
| 混合分配 641 件 / 38 区 | 48.358 | 5.340 | 89.0% | 57.445 | 6.291 |
| 混合分配 2,000 件 / 80 区 | 257.859 | 16.944 | 93.4% | 323.071 | 23.161 |
| 顾客上货，恰好满足预算 | 0.770 | 0.206 | 73.2% | 0.919 | 0.336 |
| 顾客上货，低于预算 | 0.763 | 0.228 | 70.1% | 0.912 | 0.387 |
| 顾客上货，允许抹零 | 1.979 | 0.571 | 71.1% | 3.032 | 0.827 |

<details>
<summary>各轮中位耗时、P95、GC 计数和结果摘要</summary>

```text
baseline 1 E10BB8A1005E59169D88B15964D35691704ADA34F7F217A4590F4799F1D2A6CD
storage641 median=42.185ms p95=54.017ms gc0=493 trace=638/1848422982
mixed641 median=38.039ms p95=49.032ms gc0=360 trace=638/709625227
mixed2000 median=235.017ms p95=291.897ms gc0=863 trace=1781/884920991
counterExact median=0.770ms p95=0.919ms gc0=0 trace=295/11x1/23x1/35x1/47x1/5x1
counterUnder median=0.780ms p95=0.912ms gc0=0 trace=295/11x1/23x1/35x1/47x1/5x1
counterRound median=2.536ms p95=3.425ms gc0=3 trace=305/11x1/23x1/35x1/47x1/5x1/0x1
current 1 9DB4FB1B30BEF55F43549E874987CE3B7603E5F52B171F4E5E6F2C5060A7C156
storage641 median=5.035ms p95=6.078ms gc0=61 trace=638/1848422982
mixed641 median=5.340ms p95=6.291ms gc0=51 trace=638/709625227
mixed2000 median=16.986ms p95=23.161ms gc0=61 trace=1781/884920991
counterExact median=0.188ms p95=0.262ms gc0=0 trace=295/11x1/23x1/35x1/47x1/5x1
counterUnder median=0.210ms p95=0.387ms gc0=0 trace=295/11x1/23x1/35x1/47x1/5x1
counterRound median=0.549ms p95=0.827ms gc0=1 trace=305/11x1/23x1/35x1/47x1/5x1/0x1
current 2 9DB4FB1B30BEF55F43549E874987CE3B7603E5F52B171F4E5E6F2C5060A7C156
storage641 median=5.251ms p95=6.461ms gc0=61 trace=638/1848422982
mixed641 median=4.871ms p95=5.718ms gc0=51 trace=638/709625227
mixed2000 median=16.595ms p95=21.981ms gc0=61 trace=1781/884920991
counterExact median=0.206ms p95=0.442ms gc0=0 trace=295/11x1/23x1/35x1/47x1/5x1
counterUnder median=0.458ms p95=0.632ms gc0=0 trace=295/11x1/23x1/35x1/47x1/5x1
counterRound median=0.616ms p95=0.841ms gc0=1 trace=305/11x1/23x1/35x1/47x1/5x1/0x1
baseline 2 E10BB8A1005E59169D88B15964D35691704ADA34F7F217A4590F4799F1D2A6CD
storage641 median=45.761ms p95=56.541ms gc0=493 trace=638/1848422982
mixed641 median=55.219ms p95=71.852ms gc0=712 trace=638/709625227
mixed2000 median=257.859ms p95=329.121ms gc0=861 trace=1781/884920991
counterExact median=0.774ms p95=0.971ms gc0=0 trace=295/11x1/23x1/35x1/47x1/5x1
counterUnder median=0.763ms p95=1.071ms gc0=0 trace=295/11x1/23x1/35x1/47x1/5x1
counterRound median=1.900ms p95=2.834ms gc0=3 trace=305/11x1/23x1/35x1/47x1/5x1/0x1
baseline 3 E10BB8A1005E59169D88B15964D35691704ADA34F7F217A4590F4799F1D2A6CD
storage641 median=39.743ms p95=48.786ms gc0=493 trace=638/1848422982
mixed641 median=48.358ms p95=57.445ms gc0=712 trace=638/709625227
mixed2000 median=264.723ms p95=323.071ms gc0=858 trace=1781/884920991
counterExact median=0.665ms p95=0.918ms gc0=0 trace=295/11x1/23x1/35x1/47x1/5x1
counterUnder median=0.725ms p95=0.883ms gc0=0 trace=295/11x1/23x1/35x1/47x1/5x1
counterRound median=1.979ms p95=3.032ms gc0=3 trace=305/11x1/23x1/35x1/47x1/5x1/0x1
current 3 9DB4FB1B30BEF55F43549E874987CE3B7603E5F52B171F4E5E6F2C5060A7C156
storage641 median=6.501ms p95=7.797ms gc0=61 trace=638/1848422982
mixed641 median=5.667ms p95=7.188ms gc0=51 trace=638/709625227
mixed2000 median=16.944ms p95=24.361ms gc0=61 trace=1781/884920991
counterExact median=0.219ms p95=0.336ms gc0=0 trace=295/11x1/23x1/35x1/47x1/5x1
counterUnder median=0.228ms p95=0.362ms gc0=0 trace=295/11x1/23x1/35x1/47x1/5x1
counterRound median=0.571ms p95=0.722ms gc0=1 trace=305/11x1/23x1/35x1/47x1/5x1/0x1
PASS: 6 workloads and 96 counter scenarios
```

</details>
