========================================================================
  Cold Sweat Demo - Storage & QoL Overhaul (Local Patcher Edition)
  《Cold Sweat Demo》仓储与便利性增强补丁（本地现场打补丁版）
  Author / 作者: Guozhen (果真)
========================================================================

[ENGLISH]

About This Release:
- Contains NO copyrighted vanilla game DLLs. Uses Mono.Cecil (MIT License)
  to back up and patch your local Assembly-CSharp.dll directly on your PC.
- Full C# source code is included in the "Source\" folder.
- Requires Windows 10 / 11 (built-in .NET Framework 4.x, no extra install).

Main Features:
1. Paginated Backpack (480 Slots Total):
   10 pages x 48 vanilla-sized slots (6x8 grid, no icon shrinking),
   with 1-10 page buttons added to the left side of the inventory panel.
2. Paginated Stash (5,400 Slots Total):
   100 pages x 54 slots with "<" / ">" group switching and 20 quick page
   buttons on the right side of the stash panel.
3. Carry Weight Boost: +200 lb added to maximum carry weight.
4. Expanded Stack Sizes:
   - Weapons, Armor, Backpacks, Attachments, and Blueprints stay at 1
     (protects weapon mods, magazine ammo, durability, and blueprint usage).
   - All other items (barter/junk, valuables, materials, meds, provisions,
     throwables, keys, ammo, etc.) stack up to max(vanilla * 10, 50)
     (vanilla 1-stack items like kettlebells and wrenches stack to 50).
   - World random loot spawn amounts remain vanilla. Tip: Drag matching
     items together or click Sort in-game to merge old single stacks.
5. In-Raid Scrapping:
   Allows scrapping items in your own backpack during raids
   (disabled on unlooted world containers to avoid bugs).
6. 5x Weapon Scrap Yield (Vanilla Repair Cost):
   Dismantling items that yield "Weapon Scrap" gives 5x output, while
   weapon repair scrap costs remain unchanged at vanilla values.

One-Click Install:
1. Exit Cold Sweat Demo completely. Back up your save folder first:
   %USERPROFILE%\AppData\LocalLow\FreezeFire Games\Cold Sweat\
2. Extract the entire archive (keep "Patcher\" intact).
3. Double-click "Install_Patch.bat".
   - Auto-detects the game directory (or drag & drop the folder containing
     "Cold Sweat.exe" into the window if prompted).
   - Patches your local Assembly-CSharp.dll in memory, backs up vanilla as
     "Assembly-CSharp.dll.bak", and copies "ColdSweatStorageMod.dll".

One-Click Uninstall / Restore Vanilla:
1. Exit Cold Sweat Demo completely.
2. Double-click "Restore_Vanilla.bat" (or delete ColdSweatStorageMod.dll
   and rename Assembly-CSharp.dll.bak back to Assembly-CSharp.dll, or
   run Steam -> Verify Integrity of Game Files).
3. Before reverting to vanilla, move items out of backpack pages 2-10 and
   stash pages 17-100, and split stacks exceeding vanilla caps.

------------------------------------------------------------------------

[中文说明]

关于本分发包:
- 本压缩包不包含任何游戏原版 DLL 文件，基于开源库 Mono.Cecil（MIT 协议）
  在玩家本地自动备份原版后现场打补丁，并附带完整源码（Source\ 目录）。
- 运行环境：Windows 10 / 11 自带 .NET Framework 4.x 即可直接运行。

包含功能:
1. 背包扩展分页：10 页 × 原生 48 格（6×8，不缩格子）= 480 格，
   背包界面左侧新增 1~10 页码按钮切换。
2. 仓库扩展分页：100 页 × 54 格 = 5,400 格，
   仓库界面右侧顶部新增 < / > 翻组按钮，每组显示 20 页快捷页码。
3. 负重上限提升：角色最大负重 +200 lb。
4. 物品堆叠优化：
   - 武器、护甲、背包、枪械配件、蓝图保持 1 格（防吞配件/弹匣/耐久/蓝图）；
   - 其余杂物/贵重品/材料/药品/食物/投掷物/钥匙/弹药等均开启堆叠，
     上限为 max(原上限 × 10, 50)（大号壶铃、扳手等可堆至 50）；
   - 保留原版野外随机刷出数量；旧存档分散物品点“整理”或互拖即可合堆。
5. 局内拆解：在局内搜索时可拆解背包里物品（箱子内未拿取物品不显示拆解）。
6. 拆解武器废料 ×5：拆解产出“Weapon Scrap”数量 ×5；维修武器消耗维持原版。

一键安装 / 还原:
1. 退出游戏并建议先备份存档：%USERPROFILE%\AppData\LocalLow\FreezeFire Games\Cold Sweat\
2. 完整解压压缩包，双击运行“Install_Patch.bat”即可自动备份并注入补丁。
3. 还原原版请退出游戏后运行“Restore_Vanilla.bat”（或在 Steam 验证完整性）。
4. 卸载换回原版前，请先将背包第 2~10 页、仓库第 17~100 页物品移回前几页并拆开超限堆叠。
