using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

class PatchAssembly {
    const int INV_SLOTS_PER_PAGE = 48;
    const int INV_PAGE_COUNT = 10;
    const int TARGET_INV_SLOTS = INV_SLOTS_PER_PAGE * INV_PAGE_COUNT; // 480
    const int TARGET_STASH_PAGES = 100; // 100 * 54 = 5400
    const float EXTRA_CARRY_WEIGHT = 200f;

    static TypeDefinition GetType(ModuleDefinition mod, string name) {
        var t = mod.Types.FirstOrDefault(x => x.FullName == name);
        if (t == null) throw new Exception("Type not found: " + name);
        return t;
    }

    static MethodDefinition GetMethod(TypeDefinition t, string name, int paramCount = -1) {
        var m = t.Methods.FirstOrDefault(x => x.Name == name && (paramCount < 0 || x.Parameters.Count == paramCount));
        if (m == null) throw new Exception("Method not found: " + t.FullName + "::" + name);
        return m;
    }

    static FieldDefinition GetField(TypeDefinition t, string name) {
        var f = t.Fields.FirstOrDefault(x => x.Name == name);
        if (f == null) throw new Exception("Field not found: " + t.FullName + "::" + name);
        return f;
    }

    static int Main(string[] args) {
        try {
            return Run(args);
        } catch (Exception ex) {
            Console.Error.WriteLine("[ERROR] " + ex.Message);
            return 1;
        }
    }

    static int Run(string[] args) {
        if (args.Length < 1) {
            Console.Error.WriteLine("Usage: PatchAssembly.exe <ManagedDir> [OutDllPath] [HelperDllDir]");
            return 1;
        }
        string managedDir = args[0];
        string dllPath = Path.Combine(managedDir, "Assembly-CSharp.dll");
        string outPath = args.Length > 1 ? args[1] : dllPath;
        string helperDllDir = args.Length > 2 ? args[2] : managedDir;
        string bakPath = dllPath + ".bak";
        bool hasBak = File.Exists(bakPath);
        string readPath = hasBak ? bakPath : dllPath;
        if (hasBak) {
            Console.WriteLine("Backup already exists, patching from backup: " + bakPath);
        } else {
            Console.WriteLine("Reading vanilla DLL: " + dllPath);
        }

        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(helperDllDir);
        resolver.AddSearchDirectory(managedDir);
        var rp = new ReaderParameters { AssemblyResolver = resolver, ReadWrite = false, InMemory = true };
        var asm = AssemblyDefinition.ReadAssembly(new MemoryStream(File.ReadAllBytes(readPath)), rp);
        var mod = asm.MainModule;

        if (mod.Types.Any(x => x.FullName == "HUD" && x.Methods.Any(m => m.Name == "SetInventoryPage")) ||
            mod.Types.Any(x => x.FullName == "ItemSO" && x.Fields.Any(f => f.Name == "_origMaxStacks"))) {
            Console.Error.WriteLine("[ERROR] Input Assembly-CSharp.dll appears already patched (and no clean .bak backup was read).");
            Console.Error.WriteLine("Please restore vanilla files via Steam Verify Integrity first, or make sure .bak is clean.");
            return 2;
        }

        var coreModAsm = resolver.Resolve(AssemblyNameReference.Parse("UnityEngine.CoreModule"));
        var uoDef = coreModAsm.MainModule.Types.First(x => x.FullName == "UnityEngine.Object");
        var uoOpIneq = mod.ImportReference(uoDef.Methods.First(m => m.Name == "op_Inequality" && m.Parameters.Count == 2));
        var uoOpEq = mod.ImportReference(uoDef.Methods.First(m => m.Name == "op_Equality" && m.Parameters.Count == 2));

        var goDef = coreModAsm.MainModule.Types.First(x => x.FullName == "UnityEngine.GameObject");
        var goGetActiveSelf = mod.ImportReference(goDef.Methods.First(m => m.Name == "get_activeSelf"));
        var goSetActive = mod.ImportReference(goDef.Methods.First(m => m.Name == "SetActive"));

        var compDef = coreModAsm.MainModule.Types.First(x => x.FullName == "UnityEngine.Component");
        var compGetGo = mod.ImportReference(compDef.Methods.First(m => m.Name == "get_gameObject"));

        var mscorlibAsm = resolver.Resolve(AssemblyNameReference.Parse("mscorlib"));
        var dictOpen = mscorlibAsm.MainModule.Types.First(x => x.FullName == "System.Collections.Generic.Dictionary`2");
        var dictStrIntType = new GenericInstanceType(mod.ImportReference(dictOpen));
        dictStrIntType.GenericArguments.Add(mod.TypeSystem.String);
        dictStrIntType.GenericArguments.Add(mod.TypeSystem.Int32);

        var dictCtor = new MethodReference(".ctor", mod.TypeSystem.Void, dictStrIntType) { HasThis = true };
        var dictSetItem = new MethodReference("set_Item", mod.TypeSystem.Void, dictStrIntType) { HasThis = true };
        dictSetItem.Parameters.Add(new ParameterDefinition(dictOpen.GenericParameters[0]));
        dictSetItem.Parameters.Add(new ParameterDefinition(dictOpen.GenericParameters[1]));
        var dictTryGetValue = new MethodReference("TryGetValue", mod.TypeSystem.Boolean, dictStrIntType) { HasThis = true };
        dictTryGetValue.Parameters.Add(new ParameterDefinition(dictOpen.GenericParameters[0]));
        dictTryGetValue.Parameters.Add(new ParameterDefinition(new ByReferenceType(dictOpen.GenericParameters[1])));

        var strIsNullOrEmpty = mod.ImportReference(mscorlibAsm.MainModule.Types.First(x => x.FullName == "System.String").Methods.First(m => m.Name == "IsNullOrEmpty" && m.Parameters.Count == 1));
        var listOpen = mscorlibAsm.MainModule.Types.First(x => x.FullName == "System.Collections.Generic.List`1");

        var playerStatsType = GetType(mod, "PlayerStats");
        var hudType = GetType(mod, "HUD");
        var inventoryType = GetType(mod, "Inventory");
        var saveManagerType = GetType(mod, "SaveManager");
        var stashType = GetType(mod, "Stash");
        var stashPageMgrType = GetType(mod, "StashPageManager");
        var itemSOType = GetType(mod, "ItemSO");
        var backpackSOType = GetType(mod, "BackpackSO");
        var playerInfoType = GetType(mod, "PlayerInfo");
        var dbManagerType = GetType(mod, "DatabaseManager");
        var itemSlotType = GetType(mod, "ItemSlot");

        var modHelperAsm = resolver.Resolve(AssemblyNameReference.Parse("ColdSweatStorageMod"));
        var pagerTypeDef = modHelperAsm.MainModule.Types.First(x => x.FullName == "ColdSweatStorageMod.BackpackPager");
        var mPagerSetup = mod.ImportReference(pagerTypeDef.Methods.First(m => m.Name == "Setup"));
        var mPagerGetPage = mod.ImportReference(pagerTypeDef.Methods.First(m => m.Name == "GetCurrentPage"));

        var stashPagerTypeDef = modHelperAsm.MainModule.Types.First(x => x.FullName == "ColdSweatStorageMod.StashPager");
        var mStashOnEnable = mod.ImportReference(stashPagerTypeDef.Methods.First(m => m.Name == "OnEnableStashPages"));
        var mStashOnPageShown = mod.ImportReference(stashPagerTypeDef.Methods.First(m => m.Name == "OnPageShown"));

        // 0. Hook HUD.Initialize() -> BackpackPager.Setup(...), add HUD.SetInventoryPage(int), paginate HUD.UpdateInventorySlotVisibility(), optimize Copy/MakeSame
        {
            var fInvSlotsParent = GetField(hudType, "inventorySlotsParent");
            var fPlayerInvPanel = GetField(hudType, "playerInventoryPanel");
            var fStashPageBtns = GetField(hudType, "stashPageButtons");

            var mHudInit = GetMethod(hudType, "Initialize", 0);
            var mAssignSlots = GetMethod(hudType, "AssignItemSlots", 0);
            mHudInit.Body.SimplifyMacros();
            var hil = mHudInit.Body.GetILProcessor();
            var callAssign = mHudInit.Body.Instructions.First(i => i.OpCode == OpCodes.Call && i.Operand == mAssignSlots);
            var ldargBeforeAssign = callAssign.Previous;
            hil.InsertBefore(ldargBeforeAssign, hil.Create(OpCodes.Ldarg_0));
            hil.InsertBefore(ldargBeforeAssign, hil.Create(OpCodes.Ldfld, fInvSlotsParent));
            hil.InsertBefore(ldargBeforeAssign, hil.Create(OpCodes.Ldarg_0));
            hil.InsertBefore(ldargBeforeAssign, hil.Create(OpCodes.Ldfld, fPlayerInvPanel));
            hil.InsertBefore(ldargBeforeAssign, hil.Create(OpCodes.Ldarg_0));
            hil.InsertBefore(ldargBeforeAssign, hil.Create(OpCodes.Ldfld, fStashPageBtns));
            hil.InsertBefore(ldargBeforeAssign, hil.Create(OpCodes.Ldarg_0));
            hil.InsertBefore(ldargBeforeAssign, hil.Create(OpCodes.Call, compGetGo));
            hil.InsertBefore(ldargBeforeAssign, hil.Create(OpCodes.Call, mPagerSetup));
            mHudInit.Body.OptimizeMacros();

            var mUpdateVis = GetMethod(hudType, "UpdateInventorySlotVisibility", 0);
            var fHudPlayerInfo = GetField(hudType, "playerInfo");
            var fPiStats = GetField(playerInfoType, "stats");
            var mGetCurrInvSlots = GetMethod(playerStatsType, "get_currentInventorySlots", 0);
            var fHudInvSlots = GetField(hudType, "inventoryItemSlots");
            var listItemSlotType = (GenericInstanceType)fHudInvSlots.FieldType;
            var listSlotGetCount = new MethodReference("get_Count", mod.TypeSystem.Int32, listItemSlotType) { HasThis = true };
            var listSlotGetItem = new MethodReference("get_Item", listOpen.GenericParameters[0], listItemSlotType) { HasThis = true };
            listSlotGetItem.Parameters.Add(new ParameterDefinition(mod.TypeSystem.Int32));

            var uil = mUpdateVis.Body.GetILProcessor();
            mUpdateVis.Body.Instructions.Clear();
            mUpdateVis.Body.Variables.Clear();
            mUpdateVis.Body.ExceptionHandlers.Clear();

            var vMax = new VariableDefinition(mod.TypeSystem.Int32);
            var vStart = new VariableDefinition(mod.TypeSystem.Int32);
            var vEnd = new VariableDefinition(mod.TypeSystem.Int32);
            var vIdx = new VariableDefinition(mod.TypeSystem.Int32);
            var vActive = new VariableDefinition(mod.TypeSystem.Boolean);
            var vSlotObj = new VariableDefinition(itemSlotType);
            mUpdateVis.Body.Variables.Add(vMax);
            mUpdateVis.Body.Variables.Add(vStart);
            mUpdateVis.Body.Variables.Add(vEnd);
            mUpdateVis.Body.Variables.Add(vIdx);
            mUpdateVis.Body.Variables.Add(vActive);
            mUpdateVis.Body.Variables.Add(vSlotObj);
            mUpdateVis.Body.InitLocals = true;

            var lblRet = uil.Create(OpCodes.Ret);
            var lblEndClamped = uil.Create(OpCodes.Ldc_I4_0);
            var lblLoopCond = uil.Create(OpCodes.Ldloc, vIdx);
            var lblLoopBody = uil.Create(OpCodes.Ldloc, vIdx);
            var lblFalseActive = uil.Create(OpCodes.Ldc_I4_0);
            var lblStoreActive = uil.Create(OpCodes.Stloc, vActive);
            var lblLoopNext = uil.Create(OpCodes.Ldloc, vIdx);

            uil.Append(uil.Create(OpCodes.Ldarg_0));
            uil.Append(uil.Create(OpCodes.Ldfld, fHudPlayerInfo));
            uil.Append(uil.Create(OpCodes.Ldnull));
            uil.Append(uil.Create(OpCodes.Call, uoOpEq));
            uil.Append(uil.Create(OpCodes.Brtrue, lblRet));

            uil.Append(uil.Create(OpCodes.Ldarg_0));
            uil.Append(uil.Create(OpCodes.Ldfld, fHudPlayerInfo));
            uil.Append(uil.Create(OpCodes.Ldfld, fPiStats));
            uil.Append(uil.Create(OpCodes.Ldnull));
            uil.Append(uil.Create(OpCodes.Call, uoOpEq));
            uil.Append(uil.Create(OpCodes.Brtrue, lblRet));

            uil.Append(uil.Create(OpCodes.Ldarg_0));
            uil.Append(uil.Create(OpCodes.Ldfld, fHudPlayerInfo));
            uil.Append(uil.Create(OpCodes.Ldfld, fPiStats));
            uil.Append(uil.Create(OpCodes.Callvirt, mGetCurrInvSlots));
            uil.Append(uil.Create(OpCodes.Stloc, vMax));

            uil.Append(uil.Create(OpCodes.Call, mPagerGetPage));
            uil.Append(uil.Create(OpCodes.Ldc_I4, INV_SLOTS_PER_PAGE));
            uil.Append(uil.Create(OpCodes.Mul));
            uil.Append(uil.Create(OpCodes.Stloc, vStart));

            uil.Append(uil.Create(OpCodes.Ldloc, vStart));
            uil.Append(uil.Create(OpCodes.Ldc_I4, INV_SLOTS_PER_PAGE));
            uil.Append(uil.Create(OpCodes.Add));
            uil.Append(uil.Create(OpCodes.Stloc, vEnd));

            uil.Append(uil.Create(OpCodes.Ldloc, vMax));
            uil.Append(uil.Create(OpCodes.Ldloc, vEnd));
            uil.Append(uil.Create(OpCodes.Bge, lblEndClamped));
            uil.Append(uil.Create(OpCodes.Ldloc, vMax));
            uil.Append(uil.Create(OpCodes.Stloc, vEnd));

            uil.Append(lblEndClamped);
            uil.Append(uil.Create(OpCodes.Stloc, vIdx));
            uil.Append(uil.Create(OpCodes.Br, lblLoopCond));

            uil.Append(lblLoopBody);
            uil.Append(uil.Create(OpCodes.Ldloc, vStart));
            uil.Append(uil.Create(OpCodes.Blt, lblFalseActive));
            uil.Append(uil.Create(OpCodes.Ldloc, vIdx));
            uil.Append(uil.Create(OpCodes.Ldloc, vEnd));
            uil.Append(uil.Create(OpCodes.Clt));
            uil.Append(uil.Create(OpCodes.Br, lblStoreActive));

            uil.Append(lblFalseActive);
            uil.Append(lblStoreActive);

            uil.Append(uil.Create(OpCodes.Ldarg_0));
            uil.Append(uil.Create(OpCodes.Ldfld, fHudInvSlots));
            uil.Append(uil.Create(OpCodes.Ldloc, vIdx));
            uil.Append(uil.Create(OpCodes.Callvirt, listSlotGetItem));
            uil.Append(uil.Create(OpCodes.Stloc, vSlotObj));

            uil.Append(uil.Create(OpCodes.Ldloc, vSlotObj));
            uil.Append(uil.Create(OpCodes.Ldnull));
            uil.Append(uil.Create(OpCodes.Call, uoOpIneq));
            uil.Append(uil.Create(OpCodes.Brfalse, lblLoopNext));

            uil.Append(uil.Create(OpCodes.Ldloc, vSlotObj));
            uil.Append(uil.Create(OpCodes.Callvirt, compGetGo));
            uil.Append(uil.Create(OpCodes.Callvirt, goGetActiveSelf));
            uil.Append(uil.Create(OpCodes.Ldloc, vActive));
            uil.Append(uil.Create(OpCodes.Beq, lblLoopNext));

            uil.Append(uil.Create(OpCodes.Ldloc, vSlotObj));
            uil.Append(uil.Create(OpCodes.Callvirt, compGetGo));
            uil.Append(uil.Create(OpCodes.Ldloc, vActive));
            uil.Append(uil.Create(OpCodes.Callvirt, goSetActive));

            uil.Append(lblLoopNext);
            uil.Append(uil.Create(OpCodes.Ldc_I4_1));
            uil.Append(uil.Create(OpCodes.Add));
            uil.Append(uil.Create(OpCodes.Stloc, vIdx));

            uil.Append(lblLoopCond);
            uil.Append(uil.Create(OpCodes.Ldarg_0));
            uil.Append(uil.Create(OpCodes.Ldfld, fHudInvSlots));
            uil.Append(uil.Create(OpCodes.Callvirt, listSlotGetCount));
            uil.Append(uil.Create(OpCodes.Blt, lblLoopBody));
            uil.Append(lblRet);
            mUpdateVis.Body.OptimizeMacros();

            var mCopyData = GetMethod(hudType, "CopyInventoryAndEquipmentDataToSlots", 0);
            var mUpdateSlot = GetMethod(itemSlotType, "UpdateSlot", 2);
            var fSlotItem = GetField(itemSlotType, "item");

            // Optimize CopyInventoryAndEquipmentDataToSlots: skip UI UpdateSlot for inactive inventory slots (just assign slot.item)
            {
                mCopyData.Body.SimplifyMacros();
                var cil = mCopyData.Body.GetILProcessor();
                // First call to UpdateSlot in CopyInventoryAndEquipmentDataToSlots is for inventoryItemSlots[i]
                var firstUpdateCall = mCopyData.Body.Instructions.First(i => i.OpCode == OpCodes.Callvirt && i.Operand == mUpdateSlot);
                // Stack before firstUpdateCall has: (ItemSlot, ItemSO, 0)
                // Insert check right before pushing ItemSO (actually we have a local V_0=i and V_1=ItemSO, so simplest: check activeSelf before calling UpdateSlot!)
                // Before firstUpdateCall: Ldarg_0, Ldfld inventoryItemSlots, Ldloc_0, Callvirt get_Item, Ldloc_1, Ldc_I4_0, Callvirt UpdateSlot
                var ldloc1 = firstUpdateCall.Previous.Previous; // Ldloc_1 (ItemSO)
                var getSlotInstr = ldloc1.Previous; // Callvirt get_Item
                var vTmpSlot = new VariableDefinition(itemSlotType);
                mCopyData.Body.Variables.Add(vTmpSlot);
                var lblDoFull = cil.Create(OpCodes.Ldloc, vTmpSlot);
                var lblAfterUpdate = firstUpdateCall.Next;

                // Replace (getSlot -> ldloc.1 -> ldc.i4.0 -> UpdateSlot) with: stloc vTmpSlot; if (vTmpSlot.gameObject.activeSelf) { vTmpSlot.UpdateSlot(V_1, false); } else { vTmpSlot.item = V_1; }
                cil.InsertAfter(getSlotInstr, cil.Create(OpCodes.Stloc, vTmpSlot));
                var stTmp = getSlotInstr.Next;
                cil.InsertAfter(stTmp, cil.Create(OpCodes.Ldloc, vTmpSlot));
                cil.InsertAfter(stTmp.Next, cil.Create(OpCodes.Callvirt, compGetGo));
                cil.InsertAfter(stTmp.Next.Next, cil.Create(OpCodes.Callvirt, goGetActiveSelf));
                cil.InsertAfter(stTmp.Next.Next.Next, cil.Create(OpCodes.Brtrue, lblDoFull));
                cil.InsertAfter(stTmp.Next.Next.Next.Next, cil.Create(OpCodes.Ldloc, vTmpSlot));
                cil.InsertAfter(stTmp.Next.Next.Next.Next.Next, cil.Create(OpCodes.Ldloc_1));
                cil.InsertAfter(stTmp.Next.Next.Next.Next.Next.Next, cil.Create(OpCodes.Stfld, fSlotItem));
                cil.InsertAfter(stTmp.Next.Next.Next.Next.Next.Next.Next, cil.Create(OpCodes.Br, lblAfterUpdate));
                cil.InsertBefore(ldloc1, lblDoFull);
                mCopyData.Body.OptimizeMacros();
            }

            // Optimize MakePlayerInventoryScriptSameAsHudItemSlots: skip UI UpdateSlot for inactive inventory slots
            {
                var mMakeSame = GetMethod(hudType, "MakePlayerInventoryScriptSameAsHudItemSlots", 0);
                mMakeSame.Body.SimplifyMacros();
                var mil = mMakeSame.Body.GetILProcessor();
                var updateCall = mMakeSame.Body.Instructions.First(i => i.OpCode == OpCodes.Callvirt && i.Operand == mUpdateSlot);
                // Stack before updateCall: slot, item, 0. Let's find the start of that statement (right after set_Item)
                var setItemCall = mMakeSame.Body.Instructions.First(i => i.OpCode == OpCodes.Callvirt && ((MethodReference)i.Operand).Name == "set_Item");
                var stmtStart = setItemCall.Next; // Ldarg_0
                var afterStmt = updateCall.Next;  // Ldloc_0
                mil.InsertBefore(stmtStart, mil.Create(OpCodes.Ldarg_0));
                mil.InsertBefore(stmtStart, mil.Create(OpCodes.Ldfld, fHudInvSlots));
                mil.InsertBefore(stmtStart, mil.Create(OpCodes.Ldloc_0));
                mil.InsertBefore(stmtStart, mil.Create(OpCodes.Callvirt, listSlotGetItem));
                mil.InsertBefore(stmtStart, mil.Create(OpCodes.Callvirt, compGetGo));
                mil.InsertBefore(stmtStart, mil.Create(OpCodes.Callvirt, goGetActiveSelf));
                mil.InsertBefore(stmtStart, mil.Create(OpCodes.Brfalse, afterStmt));
                mMakeSame.Body.OptimizeMacros();
            }

            // Add HUD.SetInventoryPage(int page)
            var mSetPage = new MethodDefinition("SetInventoryPage", MethodAttributes.Public, mod.TypeSystem.Void);
            mSetPage.Parameters.Add(new ParameterDefinition("page", ParameterAttributes.None, mod.TypeSystem.Int32));
            var spil = mSetPage.Body.GetILProcessor();
            spil.Append(spil.Create(OpCodes.Ldarg_0));
            spil.Append(spil.Create(OpCodes.Call, mUpdateVis));
            spil.Append(spil.Create(OpCodes.Ldarg_0));
            spil.Append(spil.Create(OpCodes.Call, mCopyData));
            spil.Append(spil.Create(OpCodes.Ret));
            hudType.Methods.Add(mSetPage);

            Console.WriteLine("Patched HUD pagination (" + INV_PAGE_COUNT + " pages x " + INV_SLOTS_PER_PAGE + " slots = " + TARGET_INV_SLOTS + ")");
        }

        // 1. PlayerStats.get_currentInventorySlots() -> return TARGET_INV_SLOTS
        {
            var m = GetMethod(playerStatsType, "get_currentInventorySlots", 0);
            var il = m.Body.GetILProcessor();
            m.Body.Instructions.Clear();
            m.Body.Variables.Clear();
            m.Body.ExceptionHandlers.Clear();
            il.Append(il.Create(OpCodes.Ldc_I4, TARGET_INV_SLOTS));
            il.Append(il.Create(OpCodes.Ret));
            m.Body.OptimizeMacros();
            Console.WriteLine("Patched PlayerStats::get_currentInventorySlots -> " + TARGET_INV_SLOTS);
        }

        // 2. HUD.CanApplyNewBackpack -> return true
        {
            var m = GetMethod(hudType, "CanApplyNewBackpack", 2);
            var il = m.Body.GetILProcessor();
            m.Body.Instructions.Clear();
            m.Body.Variables.Clear();
            m.Body.ExceptionHandlers.Clear();
            il.Append(il.Create(OpCodes.Ldc_I4_1));
            il.Append(il.Create(OpCodes.Ret));
            Console.WriteLine("Patched HUD::CanApplyNewBackpack -> true");
        }

        // 3. HUD.ApplyBackpackChange(ItemSO newBackpackItem)
        {
            var m = GetMethod(hudType, "ApplyBackpackChange", 1);
            var il = m.Body.GetILProcessor();
            m.Body.Instructions.Clear();
            m.Body.Variables.Clear();
            m.Body.ExceptionHandlers.Clear();
            var vBp = new VariableDefinition(backpackSOType);
            m.Body.Variables.Add(vBp);
            m.Body.InitLocals = true;

            var fPlayerInfo = GetField(hudType, "playerInfo");
            var fStats = GetField(playerInfoType, "stats");
            var fBonusSlots = GetField(playerStatsType, "bonusInventorySlots");
            var fSlotBonus = GetField(backpackSOType, "inventorySlotBonus");
            var mUpdateVis = GetMethod(hudType, "UpdateInventorySlotVisibility", 0);

            var lblSkip = il.Create(OpCodes.Ldc_I4_1);
            var lblZero = il.Create(OpCodes.Ldc_I4_0);
            var lblStore = il.Create(OpCodes.Stfld, fBonusSlots);

            il.Append(il.Create(OpCodes.Ldarg_0));
            il.Append(il.Create(OpCodes.Ldfld, fPlayerInfo));
            il.Append(il.Create(OpCodes.Ldnull));
            il.Append(il.Create(OpCodes.Call, uoOpIneq));
            il.Append(il.Create(OpCodes.Brfalse, lblSkip));

            il.Append(il.Create(OpCodes.Ldarg_0));
            il.Append(il.Create(OpCodes.Ldfld, fPlayerInfo));
            il.Append(il.Create(OpCodes.Ldfld, fStats));
            il.Append(il.Create(OpCodes.Ldnull));
            il.Append(il.Create(OpCodes.Call, uoOpIneq));
            il.Append(il.Create(OpCodes.Brfalse, lblSkip));

            il.Append(il.Create(OpCodes.Ldarg_1));
            il.Append(il.Create(OpCodes.Isinst, backpackSOType));
            il.Append(il.Create(OpCodes.Stloc, vBp));

            il.Append(il.Create(OpCodes.Ldarg_0));
            il.Append(il.Create(OpCodes.Ldfld, fPlayerInfo));
            il.Append(il.Create(OpCodes.Ldfld, fStats));

            il.Append(il.Create(OpCodes.Ldloc, vBp));
            il.Append(il.Create(OpCodes.Ldnull));
            il.Append(il.Create(OpCodes.Call, uoOpIneq));
            il.Append(il.Create(OpCodes.Brfalse, lblZero));

            il.Append(il.Create(OpCodes.Ldloc, vBp));
            il.Append(il.Create(OpCodes.Ldfld, fSlotBonus));
            il.Append(il.Create(OpCodes.Br, lblStore));

            il.Append(lblZero);
            il.Append(lblStore);

            il.Append(il.Create(OpCodes.Ldarg_0));
            il.Append(il.Create(OpCodes.Call, mUpdateVis));

            il.Append(lblSkip);
            il.Append(il.Create(OpCodes.Ret));
            m.Body.OptimizeMacros();
            Console.WriteLine("Patched HUD::ApplyBackpackChange");
        }

        var fInvList = GetField(inventoryType, "inventory");
        var listItemSOType = (GenericInstanceType)fInvList.FieldType;
        var listItemSOGetCount = new MethodReference("get_Count", mod.TypeSystem.Int32, listItemSOType) { HasThis = true };
        var listItemSOAdd = new MethodReference("Add", mod.TypeSystem.Void, listItemSOType) { HasThis = true };
        listItemSOAdd.Parameters.Add(new ParameterDefinition(listOpen.GenericParameters[0]));

        // 4. Inventory.PopulateNewItemSlotWithThisItem -> pad inventory list up to TARGET_INV_SLOTS
        {
            var m = GetMethod(inventoryType, "PopulateNewItemSlotWithThisItem", 1);
            m.Body.SimplifyMacros();
            var il = m.Body.GetILProcessor();
            var origFirst = m.Body.Instructions[0];
            var lblCheck = il.Create(OpCodes.Ldarg_0);
            var lblLoop = il.Create(OpCodes.Ldarg_0);

            il.InsertBefore(origFirst, il.Create(OpCodes.Br, lblCheck));
            il.InsertBefore(origFirst, lblLoop);
            il.InsertBefore(origFirst, il.Create(OpCodes.Ldfld, fInvList));
            il.InsertBefore(origFirst, il.Create(OpCodes.Ldnull));
            il.InsertBefore(origFirst, il.Create(OpCodes.Callvirt, listItemSOAdd));

            il.InsertBefore(origFirst, lblCheck);
            il.InsertBefore(origFirst, il.Create(OpCodes.Ldfld, fInvList));
            il.InsertBefore(origFirst, il.Create(OpCodes.Callvirt, listItemSOGetCount));
            il.InsertBefore(origFirst, il.Create(OpCodes.Ldc_I4, TARGET_INV_SLOTS));
            il.InsertBefore(origFirst, il.Create(OpCodes.Blt, lblLoop));
            m.Body.OptimizeMacros();
            Console.WriteLine("Patched Inventory::PopulateNewItemSlotWithThisItem (pad to " + TARGET_INV_SLOTS + ")");
        }

        // 5. SaveManager.LoadPlayersCurrentInventory -> pad inventory list up to TARGET_INV_SLOTS
        {
            var m = GetMethod(saveManagerType, "LoadPlayersCurrentInventory", 0);
            m.Body.SimplifyMacros();
            var il = m.Body.GetILProcessor();
            var fSmPlayerInfo = GetField(saveManagerType, "playerInfo");
            var fPiInv = GetField(playerInfoType, "inventory");

            var lastRet = m.Body.Instructions.Last(i => i.OpCode == OpCodes.Ret);
            var lblCheck = il.Create(OpCodes.Ldarg_0);
            var lblLoop = il.Create(OpCodes.Ldarg_0);

            il.InsertBefore(lastRet, il.Create(OpCodes.Br, lblCheck));
            il.InsertBefore(lastRet, lblLoop);
            il.InsertBefore(lastRet, il.Create(OpCodes.Ldfld, fSmPlayerInfo));
            il.InsertBefore(lastRet, il.Create(OpCodes.Ldfld, fPiInv));
            il.InsertBefore(lastRet, il.Create(OpCodes.Ldfld, fInvList));
            il.InsertBefore(lastRet, il.Create(OpCodes.Ldnull));
            il.InsertBefore(lastRet, il.Create(OpCodes.Callvirt, listItemSOAdd));

            il.InsertBefore(lastRet, lblCheck);
            il.InsertBefore(lastRet, il.Create(OpCodes.Ldfld, fSmPlayerInfo));
            il.InsertBefore(lastRet, il.Create(OpCodes.Ldfld, fPiInv));
            il.InsertBefore(lastRet, il.Create(OpCodes.Ldfld, fInvList));
            il.InsertBefore(lastRet, il.Create(OpCodes.Callvirt, listItemSOGetCount));
            il.InsertBefore(lastRet, il.Create(OpCodes.Ldc_I4, TARGET_INV_SLOTS));
            il.InsertBefore(lastRet, il.Create(OpCodes.Blt, lblLoop));
            m.Body.OptimizeMacros();
            Console.WriteLine("Patched SaveManager::LoadPlayersCurrentInventory (pad to " + TARGET_INV_SLOTS + ")");
        }

        var fStashPages = GetField(stashType, "stashPages");
        var listStashPageType = (GenericInstanceType)fStashPages.FieldType;
        var listStashPageGetCount = new MethodReference("get_Count", mod.TypeSystem.Int32, listStashPageType) { HasThis = true };
        var mInitNewStashPage = GetMethod(stashType, "InitNewStashPage", 0);

        // 6. Stash.InitNewStashPage -> guard >= TARGET_STASH_PAGES
        {
            mInitNewStashPage.Body.SimplifyMacros();
            var il = mInitNewStashPage.Body.GetILProcessor();
            var origFirst = mInitNewStashPage.Body.Instructions[0];
            il.InsertBefore(origFirst, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(origFirst, il.Create(OpCodes.Ldfld, fStashPages));
            il.InsertBefore(origFirst, il.Create(OpCodes.Callvirt, listStashPageGetCount));
            il.InsertBefore(origFirst, il.Create(OpCodes.Ldc_I4, TARGET_STASH_PAGES));
            il.InsertBefore(origFirst, il.Create(OpCodes.Blt, origFirst));
            il.InsertBefore(origFirst, il.Create(OpCodes.Ret));
            mInitNewStashPage.Body.OptimizeMacros();
            Console.WriteLine("Patched Stash::InitNewStashPage (cap " + TARGET_STASH_PAGES + ")");
        }

        // 7. Stash.Start -> pad stashPages up to TARGET_STASH_PAGES
        {
            var m = GetMethod(stashType, "Start", 0);
            m.Body.SimplifyMacros();
            var il = m.Body.GetILProcessor();
            var origFirst = m.Body.Instructions[0];
            var lblCheck = il.Create(OpCodes.Ldarg_0);
            var lblLoop = il.Create(OpCodes.Ldarg_0);

            il.InsertBefore(origFirst, il.Create(OpCodes.Br, lblCheck));
            il.InsertBefore(origFirst, lblLoop);
            il.InsertBefore(origFirst, il.Create(OpCodes.Callvirt, mInitNewStashPage));

            il.InsertBefore(origFirst, lblCheck);
            il.InsertBefore(origFirst, il.Create(OpCodes.Ldfld, fStashPages));
            il.InsertBefore(origFirst, il.Create(OpCodes.Callvirt, listStashPageGetCount));
            il.InsertBefore(origFirst, il.Create(OpCodes.Ldc_I4, TARGET_STASH_PAGES));
            il.InsertBefore(origFirst, il.Create(OpCodes.Blt, lblLoop));
            m.Body.OptimizeMacros();
            Console.WriteLine("Patched Stash::Start (pad to " + TARGET_STASH_PAGES + " pages)");
        }

        // 8. SaveManager.LoadStash -> pad stashPages up to TARGET_STASH_PAGES
        {
            var m = GetMethod(saveManagerType, "LoadStash", 0);
            m.Body.SimplifyMacros();
            var il = m.Body.GetILProcessor();
            var fSmPlayerInfo = GetField(saveManagerType, "playerInfo");
            var fPiStash = GetField(playerInfoType, "stash");

            var lastRet = m.Body.Instructions.Last(i => i.OpCode == OpCodes.Ret);
            var lblCheck = il.Create(OpCodes.Ldarg_0);
            var lblLoop = il.Create(OpCodes.Ldarg_0);
            var padEntry = il.Create(OpCodes.Br, lblCheck);

            foreach (var instr in m.Body.Instructions.ToList()) {
                if (instr != lastRet && instr.OpCode == OpCodes.Ret) {
                    instr.OpCode = OpCodes.Br;
                    instr.Operand = padEntry;
                }
            }

            il.InsertBefore(lastRet, padEntry);
            il.InsertBefore(lastRet, lblLoop);
            il.InsertBefore(lastRet, il.Create(OpCodes.Ldfld, fSmPlayerInfo));
            il.InsertBefore(lastRet, il.Create(OpCodes.Ldfld, fPiStash));
            il.InsertBefore(lastRet, il.Create(OpCodes.Callvirt, mInitNewStashPage));

            il.InsertBefore(lastRet, lblCheck);
            il.InsertBefore(lastRet, il.Create(OpCodes.Ldfld, fSmPlayerInfo));
            il.InsertBefore(lastRet, il.Create(OpCodes.Ldfld, fPiStash));
            il.InsertBefore(lastRet, il.Create(OpCodes.Ldfld, fStashPages));
            il.InsertBefore(lastRet, il.Create(OpCodes.Callvirt, listStashPageGetCount));
            il.InsertBefore(lastRet, il.Create(OpCodes.Ldc_I4, TARGET_STASH_PAGES));
            il.InsertBefore(lastRet, il.Create(OpCodes.Blt, lblLoop));
            m.Body.OptimizeMacros();
            Console.WriteLine("Patched SaveManager::LoadStash (pad to " + TARGET_STASH_PAGES + " pages)");
        }

        // 8b. StashPageManager.OnEnable, Stash.ShowPage, HUD.OpenStashScreen -> StashPager UI (20 double-col buttons + </> groups for 100 pages)
        {
            var mSpmEnable = GetMethod(stashPageMgrType, "OnEnable", 0);
            var fSpmStash = GetField(stashPageMgrType, "stash");
            var fSpmBtns = GetField(stashPageMgrType, "stashPageButtons");
            var sil = mSpmEnable.Body.GetILProcessor();
            mSpmEnable.Body.Instructions.Clear();
            mSpmEnable.Body.Variables.Clear();
            mSpmEnable.Body.ExceptionHandlers.Clear();
            var lblSpmRet = sil.Create(OpCodes.Ret);
            sil.Append(sil.Create(OpCodes.Ldarg_0));
            sil.Append(sil.Create(OpCodes.Ldfld, fSpmStash));
            sil.Append(sil.Create(OpCodes.Ldnull));
            sil.Append(sil.Create(OpCodes.Call, uoOpEq));
            sil.Append(sil.Create(OpCodes.Brtrue, lblSpmRet));
            sil.Append(sil.Create(OpCodes.Ldarg_0));
            sil.Append(sil.Create(OpCodes.Ldfld, fSpmStash));
            sil.Append(sil.Create(OpCodes.Ldarg_0));
            sil.Append(sil.Create(OpCodes.Ldfld, fSpmBtns));
            sil.Append(sil.Create(OpCodes.Ldarg_0));
            sil.Append(sil.Create(OpCodes.Ldfld, fSpmStash));
            sil.Append(sil.Create(OpCodes.Ldfld, fStashPages));
            sil.Append(sil.Create(OpCodes.Callvirt, listStashPageGetCount));
            sil.Append(sil.Create(OpCodes.Call, mStashOnEnable));
            sil.Append(lblSpmRet);
            mSpmEnable.Body.OptimizeMacros();

            var mShowPage = GetMethod(stashType, "ShowPage", 1);
            mShowPage.Body.SimplifyMacros();
            var spRet = mShowPage.Body.Instructions.Last(i => i.OpCode == OpCodes.Ret);
            var spil2 = mShowPage.Body.GetILProcessor();
            spil2.InsertBefore(spRet, spil2.Create(OpCodes.Ldarg_1));
            spil2.InsertBefore(spRet, spil2.Create(OpCodes.Call, mStashOnPageShown));
            mShowPage.Body.OptimizeMacros();

            var mOpenStash = GetMethod(hudType, "OpenStashScreen", 1);
            mOpenStash.Body.SimplifyMacros();
            var osRet = mOpenStash.Body.Instructions.Last(i => i.OpCode == OpCodes.Ret);
            var osil = mOpenStash.Body.GetILProcessor();
            osil.InsertBefore(osRet, osil.Create(OpCodes.Ldarg_1));
            osil.InsertBefore(osRet, osil.Create(OpCodes.Call, mStashOnPageShown));
            mOpenStash.Body.OptimizeMacros();
            Console.WriteLine("Patched StashPageManager / Stash::ShowPage / HUD::OpenStashScreen -> StashPager");
        }

        // 9. PlayerStats.GetMaxCarryWeight & GetCurrentWeightPercentage (+EXTRA_CARRY_WEIGHT lb)
        {
            var m1 = GetMethod(playerStatsType, "GetMaxCarryWeight", 0);
            m1.Body.SimplifyMacros();
            var il1 = m1.Body.GetILProcessor();
            var ret1 = m1.Body.Instructions.Last(i => i.OpCode == OpCodes.Ret);
            il1.InsertBefore(ret1, il1.Create(OpCodes.Ldc_R4, EXTRA_CARRY_WEIGHT));
            il1.InsertBefore(ret1, il1.Create(OpCodes.Add));
            m1.Body.OptimizeMacros();

            var m2 = GetMethod(playerStatsType, "GetCurrentWeightPercentage", 0);
            m2.Body.SimplifyMacros();
            var il2 = m2.Body.GetILProcessor();
            var div2 = m2.Body.Instructions.Last(i => i.OpCode == OpCodes.Div);
            il2.InsertBefore(div2, il2.Create(OpCodes.Ldc_R4, EXTRA_CARRY_WEIGHT));
            il2.InsertBefore(div2, il2.Create(OpCodes.Add));
            m2.Body.OptimizeMacros();
            Console.WriteLine("Patched PlayerStats carry weight (+" + EXTRA_CARRY_WEIGHT + " lb)");
        }

        // 10. ItemSO stack boost (non-equipment/blueprint: max(orig * 10, 50), preserving original maxStackSize for SetRandomAmount)
        {
            var weaponSOType = GetType(mod, "WeaponSO");
            var armorSOType = GetType(mod, "ArmorSO");
            var attachmentSOType = GetType(mod, "AttachmentSO");
            var blueprintSOType = GetType(mod, "BlueprintSO");
            var fCategory = GetField(itemSOType, "category");

            var fOrigDict = new FieldDefinition("_origMaxStacks", FieldAttributes.Private | FieldAttributes.Static, dictStrIntType);
            itemSOType.Fields.Add(fOrigDict);

            var fMaxStack = GetField(itemSOType, "maxStackSize");
            var mGetID = GetMethod(itemSOType, "get_ID", 0);

            var mBoost = new MethodDefinition("EnsureStackBoost", MethodAttributes.Public | MethodAttributes.Static, mod.TypeSystem.Void);
            mBoost.Parameters.Add(new ParameterDefinition("item", ParameterAttributes.None, itemSOType));
            var vId = new VariableDefinition(mod.TypeSystem.String);
            var vOrigBoost = new VariableDefinition(mod.TypeSystem.Int32);
            var vCat = new VariableDefinition(mod.TypeSystem.Int32);
            var vNewMax = new VariableDefinition(mod.TypeSystem.Int32);
            mBoost.Body.Variables.Add(vId);
            mBoost.Body.Variables.Add(vOrigBoost);
            mBoost.Body.Variables.Add(vCat);
            mBoost.Body.Variables.Add(vNewMax);
            mBoost.Body.InitLocals = true;
            var bil = mBoost.Body.GetILProcessor();

            var lblDictReady = bil.Create(OpCodes.Ldarg_0);
            var lblCatOk = bil.Create(OpCodes.Ldarg_0);
            var lblHaveOrig = bil.Create(OpCodes.Ldarg_0);
            var lblSetMax = bil.Create(OpCodes.Ldarg_0);
            var lblDone = bil.Create(OpCodes.Ret);

            bil.Append(bil.Create(OpCodes.Ldsfld, fOrigDict));
            bil.Append(bil.Create(OpCodes.Brtrue, lblDictReady));
            bil.Append(bil.Create(OpCodes.Newobj, dictCtor));
            bil.Append(bil.Create(OpCodes.Stsfld, fOrigDict));

            bil.Append(lblDictReady);
            bil.Append(bil.Create(OpCodes.Ldnull));
            bil.Append(bil.Create(OpCodes.Call, uoOpEq));
            bil.Append(bil.Create(OpCodes.Brtrue, lblDone));

            // Keep equipment & blueprints at maxStackSize = 1
            bil.Append(bil.Create(OpCodes.Ldarg_0));
            bil.Append(bil.Create(OpCodes.Isinst, weaponSOType));
            bil.Append(bil.Create(OpCodes.Brtrue, lblDone));

            bil.Append(bil.Create(OpCodes.Ldarg_0));
            bil.Append(bil.Create(OpCodes.Isinst, armorSOType));
            bil.Append(bil.Create(OpCodes.Brtrue, lblDone));

            bil.Append(bil.Create(OpCodes.Ldarg_0));
            bil.Append(bil.Create(OpCodes.Isinst, backpackSOType));
            bil.Append(bil.Create(OpCodes.Brtrue, lblDone));

            bil.Append(bil.Create(OpCodes.Ldarg_0));
            bil.Append(bil.Create(OpCodes.Isinst, attachmentSOType));
            bil.Append(bil.Create(OpCodes.Brtrue, lblDone));

            bil.Append(bil.Create(OpCodes.Ldarg_0));
            bil.Append(bil.Create(OpCodes.Isinst, blueprintSOType));
            bil.Append(bil.Create(OpCodes.Brtrue, lblDone));

            bil.Append(bil.Create(OpCodes.Ldarg_0));
            bil.Append(bil.Create(OpCodes.Ldfld, fCategory));
            bil.Append(bil.Create(OpCodes.Stloc, vCat));
            bil.Append(bil.Create(OpCodes.Ldloc, vCat));
            bil.Append(bil.Create(OpCodes.Ldc_I4_2));
            bil.Append(bil.Create(OpCodes.Beq, lblDone));
            bil.Append(bil.Create(OpCodes.Ldloc, vCat));
            bil.Append(bil.Create(OpCodes.Ldc_I4_4));
            bil.Append(bil.Create(OpCodes.Blt, lblCatOk));
            bil.Append(bil.Create(OpCodes.Ldloc, vCat));
            bil.Append(bil.Create(OpCodes.Ldc_I4_7));
            bil.Append(bil.Create(OpCodes.Ble, lblDone));

            bil.Append(lblCatOk);
            bil.Append(bil.Create(OpCodes.Callvirt, mGetID));
            bil.Append(bil.Create(OpCodes.Stloc, vId));

            bil.Append(bil.Create(OpCodes.Ldloc, vId));
            bil.Append(bil.Create(OpCodes.Call, strIsNullOrEmpty));
            bil.Append(bil.Create(OpCodes.Brtrue, lblDone));

            bil.Append(bil.Create(OpCodes.Ldsfld, fOrigDict));
            bil.Append(bil.Create(OpCodes.Ldloc, vId));
            bil.Append(bil.Create(OpCodes.Ldloca, vOrigBoost));
            bil.Append(bil.Create(OpCodes.Callvirt, dictTryGetValue));
            bil.Append(bil.Create(OpCodes.Brtrue, lblHaveOrig));

            bil.Append(bil.Create(OpCodes.Ldarg_0));
            bil.Append(bil.Create(OpCodes.Ldfld, fMaxStack));
            bil.Append(bil.Create(OpCodes.Ldc_I4_0));
            bil.Append(bil.Create(OpCodes.Ble, lblDone));

            bil.Append(bil.Create(OpCodes.Ldarg_0));
            bil.Append(bil.Create(OpCodes.Ldfld, fMaxStack));
            bil.Append(bil.Create(OpCodes.Ldc_I4, 1000));
            bil.Append(bil.Create(OpCodes.Bge, lblDone));

            bil.Append(bil.Create(OpCodes.Ldarg_0));
            bil.Append(bil.Create(OpCodes.Ldfld, fMaxStack));
            bil.Append(bil.Create(OpCodes.Stloc, vOrigBoost));

            bil.Append(bil.Create(OpCodes.Ldsfld, fOrigDict));
            bil.Append(bil.Create(OpCodes.Ldloc, vId));
            bil.Append(bil.Create(OpCodes.Ldloc, vOrigBoost));
            bil.Append(bil.Create(OpCodes.Callvirt, dictSetItem));

            bil.Append(lblHaveOrig);
            bil.Append(bil.Create(OpCodes.Ldfld, fMaxStack));
            bil.Append(bil.Create(OpCodes.Ldloc, vOrigBoost));
            bil.Append(bil.Create(OpCodes.Bne_Un, lblDone));

            bil.Append(bil.Create(OpCodes.Ldloc, vOrigBoost));
            bil.Append(bil.Create(OpCodes.Ldc_I4_S, (sbyte)10));
            bil.Append(bil.Create(OpCodes.Mul));
            bil.Append(bil.Create(OpCodes.Stloc, vNewMax));
            bil.Append(bil.Create(OpCodes.Ldloc, vNewMax));
            bil.Append(bil.Create(OpCodes.Ldc_I4_S, (sbyte)50));
            bil.Append(bil.Create(OpCodes.Bge, lblSetMax));
            bil.Append(bil.Create(OpCodes.Ldc_I4_S, (sbyte)50));
            bil.Append(bil.Create(OpCodes.Stloc, vNewMax));

            bil.Append(lblSetMax);
            bil.Append(bil.Create(OpCodes.Ldloc, vNewMax));
            bil.Append(bil.Create(OpCodes.Stfld, fMaxStack));

            bil.Append(lblDone);
            mBoost.Body.OptimizeMacros();
            itemSOType.Methods.Add(mBoost);

            var mOrig = new MethodDefinition("GetOriginalMaxStack", MethodAttributes.Public | MethodAttributes.Static, mod.TypeSystem.Int32);
            mOrig.Parameters.Add(new ParameterDefinition("item", ParameterAttributes.None, itemSOType));
            var vOrig = new VariableDefinition(mod.TypeSystem.Int32);
            mOrig.Body.Variables.Add(vOrig);
            mOrig.Body.InitLocals = true;
            var oil = mOrig.Body.GetILProcessor();

            var lblFallback = oil.Create(OpCodes.Ldarg_0);
            oil.Append(oil.Create(OpCodes.Ldsfld, fOrigDict));
            oil.Append(oil.Create(OpCodes.Brfalse, lblFallback));
            oil.Append(oil.Create(OpCodes.Ldarg_0));
            oil.Append(oil.Create(OpCodes.Ldnull));
            oil.Append(oil.Create(OpCodes.Call, uoOpEq));
            oil.Append(oil.Create(OpCodes.Brtrue, lblFallback));
            oil.Append(oil.Create(OpCodes.Ldarg_0));
            oil.Append(oil.Create(OpCodes.Callvirt, mGetID));
            oil.Append(oil.Create(OpCodes.Brfalse, lblFallback));

            oil.Append(oil.Create(OpCodes.Ldsfld, fOrigDict));
            oil.Append(oil.Create(OpCodes.Ldarg_0));
            oil.Append(oil.Create(OpCodes.Callvirt, mGetID));
            oil.Append(oil.Create(OpCodes.Ldloca, vOrig));
            oil.Append(oil.Create(OpCodes.Callvirt, dictTryGetValue));
            oil.Append(oil.Create(OpCodes.Brfalse, lblFallback));

            oil.Append(oil.Create(OpCodes.Ldloc, vOrig));
            oil.Append(oil.Create(OpCodes.Ret));

            oil.Append(lblFallback);
            oil.Append(oil.Create(OpCodes.Ldfld, fMaxStack));
            oil.Append(oil.Create(OpCodes.Ret));
            mOrig.Body.OptimizeMacros();
            itemSOType.Methods.Add(mOrig);

            var mItemInit = GetMethod(itemSOType, "Initialize", 2);
            mItemInit.Body.SimplifyMacros();
            var iil = mItemInit.Body.GetILProcessor();
            var iFirst = mItemInit.Body.Instructions[0];
            iil.InsertBefore(iFirst, iil.Create(OpCodes.Ldarg_0));
            iil.InsertBefore(iFirst, iil.Create(OpCodes.Call, mBoost));
            mItemInit.Body.OptimizeMacros();

            var mLoadCb = GetMethod(dbManagerType, "<LoadAllItems>b__23_0", 1);
            mLoadCb.Body.SimplifyMacros();
            var dil = mLoadCb.Body.GetILProcessor();
            var dFirst = mLoadCb.Body.Instructions[0];
            dil.InsertBefore(dFirst, dil.Create(OpCodes.Ldarg_1));
            dil.InsertBefore(dFirst, dil.Create(OpCodes.Call, mBoost));
            mLoadCb.Body.OptimizeMacros();

            var mRand = GetMethod(itemSOType, "SetRandomAmount", 1);
            var ldfldInstr = mRand.Body.Instructions.First(i => i.OpCode == OpCodes.Ldfld && i.Operand == fMaxStack);
            ldfldInstr.OpCode = OpCodes.Call;
            ldfldInstr.Operand = mOrig;
            Console.WriteLine("Patched ItemSO stack boost (x10) & preserved SetRandomAmount");
        }

        // 11. HoveringItemMenu.ShouldShowScrapButton -> allow in-raid scrapping (Inventory or Stash)
        {
            var menuType = GetType(mod, "HoveringItemMenu");
            var gmType = GetType(mod, "GameManager");
            var mmType = GetType(mod, "ModuleManager");
            var modSubType = mmType.NestedTypes.First(t => t.Name == "Module");

            var mShowScrap = GetMethod(menuType, "ShouldShowScrapButton", 0);
            var fClickedSlot = GetField(menuType, "clickedItemSlot");
            var fMenuHud = GetField(menuType, "hud");
            var fMenuItem = GetField(menuType, "item");
            var fParentPanel = GetField(itemSlotType, "parentPanel");
            var fIsInStash = GetField(hudType, "isInStash");
            var fIsQuestItem = GetField(itemSOType, "isQuestItem");
            var mIsScrappable = GetMethod(itemSOType, "IsScrappable", 0);
            var mIsEquipped = GetMethod(menuType, "ItemIsEquipped", 0);
            var fGmInst = GetField(gmType, "Instance");
            var fGmModMgr = GetField(gmType, "moduleManager");
            var mGetModInfo = GetMethod(mmType, "GetModuleInfo", 1);
            var fModLevel = GetField(modSubType, "level");

            var il = mShowScrap.Body.GetILProcessor();
            mShowScrap.Body.Instructions.Clear();
            mShowScrap.Body.Variables.Clear();
            mShowScrap.Body.ExceptionHandlers.Clear();

            var lblRetFalse = il.Create(OpCodes.Ldc_I4_0);
            var lblCheckItem = il.Create(OpCodes.Ldarg_0);

            il.Append(il.Create(OpCodes.Ldarg_0));
            il.Append(il.Create(OpCodes.Ldfld, fClickedSlot));
            il.Append(il.Create(OpCodes.Ldnull));
            il.Append(il.Create(OpCodes.Call, uoOpEq));
            il.Append(il.Create(OpCodes.Brtrue, lblCheckItem));

            il.Append(il.Create(OpCodes.Ldarg_0));
            il.Append(il.Create(OpCodes.Ldfld, fClickedSlot));
            il.Append(il.Create(OpCodes.Ldfld, fParentPanel));
            il.Append(il.Create(OpCodes.Brfalse, lblCheckItem));

            il.Append(il.Create(OpCodes.Ldarg_0));
            il.Append(il.Create(OpCodes.Ldfld, fMenuHud));
            il.Append(il.Create(OpCodes.Ldnull));
            il.Append(il.Create(OpCodes.Call, uoOpEq));
            il.Append(il.Create(OpCodes.Brtrue, lblRetFalse));

            il.Append(il.Create(OpCodes.Ldarg_0));
            il.Append(il.Create(OpCodes.Ldfld, fMenuHud));
            il.Append(il.Create(OpCodes.Ldfld, fIsInStash));
            il.Append(il.Create(OpCodes.Brfalse, lblRetFalse));

            il.Append(lblCheckItem);
            il.Append(il.Create(OpCodes.Ldfld, fMenuItem));
            il.Append(il.Create(OpCodes.Callvirt, mIsScrappable));
            il.Append(il.Create(OpCodes.Brfalse, lblRetFalse));

            il.Append(il.Create(OpCodes.Ldarg_0));
            il.Append(il.Create(OpCodes.Ldfld, fMenuItem));
            il.Append(il.Create(OpCodes.Ldfld, fIsQuestItem));
            il.Append(il.Create(OpCodes.Brtrue, lblRetFalse));

            il.Append(il.Create(OpCodes.Ldarg_0));
            il.Append(il.Create(OpCodes.Call, mIsEquipped));
            il.Append(il.Create(OpCodes.Brtrue, lblRetFalse));

            il.Append(il.Create(OpCodes.Ldsfld, fGmInst));
            il.Append(il.Create(OpCodes.Ldfld, fGmModMgr));
            il.Append(il.Create(OpCodes.Ldc_I4_6));
            il.Append(il.Create(OpCodes.Callvirt, mGetModInfo));
            il.Append(il.Create(OpCodes.Ldfld, fModLevel));
            il.Append(il.Create(OpCodes.Ldc_I4_0));
            il.Append(il.Create(OpCodes.Cgt));
            il.Append(il.Create(OpCodes.Ret));

            il.Append(lblRetFalse);
            il.Append(il.Create(OpCodes.Ret));
            mShowScrap.Body.OptimizeMacros();
            Console.WriteLine("Patched HoveringItemMenu::ShouldShowScrapButton (in-raid enabled)");
        }

        // 12. HoveringItemMenu: multiply "Weapon Scrap" yield by 5 ONLY on Scrap & Scrap button text (keep Repair cost vanilla!)
        {
            var menuType = GetType(mod, "HoveringItemMenu");
            var fMenuItem = GetField(menuType, "item");
            var fScrapToDisplay = GetField(menuType, "scrapToDisplay");
            var fScrapItem = GetField(itemSOType, "scrapItem");
            var fGoRef = GetField(itemSOType, "gameobjectReference");
            var fItemAmt = GetField(itemSOType, "amount");
            var mUoGetName = mod.ImportReference(uoDef.Methods.First(m => m.Name == "get_name" && m.Parameters.Count == 0));
            var mStrEq = mod.ImportReference(mscorlibAsm.MainModule.Types.First(x => x.FullName == "System.String").Methods.First(m => m.Name == "op_Equality" && m.Parameters.Count == 2));

            var mGetMult = new MethodDefinition("GetScrapMultiplier", MethodAttributes.Public | MethodAttributes.Static, mod.TypeSystem.Int32);
            mGetMult.Parameters.Add(new ParameterDefinition("scrap", ParameterAttributes.None, itemSOType));
            var gil = mGetMult.Body.GetILProcessor();
            var lblRetOne = gil.Create(OpCodes.Ldc_I4_1);
            gil.Append(gil.Create(OpCodes.Ldarg_0));
            gil.Append(gil.Create(OpCodes.Ldnull));
            gil.Append(gil.Create(OpCodes.Call, uoOpEq));
            gil.Append(gil.Create(OpCodes.Brtrue, lblRetOne));
            gil.Append(gil.Create(OpCodes.Ldarg_0));
            gil.Append(gil.Create(OpCodes.Ldfld, fGoRef));
            gil.Append(gil.Create(OpCodes.Ldnull));
            gil.Append(gil.Create(OpCodes.Call, uoOpEq));
            gil.Append(gil.Create(OpCodes.Brtrue, lblRetOne));
            gil.Append(gil.Create(OpCodes.Ldarg_0));
            gil.Append(gil.Create(OpCodes.Ldfld, fGoRef));
            gil.Append(gil.Create(OpCodes.Callvirt, mUoGetName));
            gil.Append(gil.Create(OpCodes.Ldstr, "Weapon Scrap"));
            gil.Append(gil.Create(OpCodes.Call, mStrEq));
            gil.Append(gil.Create(OpCodes.Brfalse, lblRetOne));
            gil.Append(gil.Create(OpCodes.Ldc_I4_5));
            gil.Append(gil.Create(OpCodes.Ret));
            gil.Append(lblRetOne);
            gil.Append(gil.Create(OpCodes.Ret));
            mGetMult.Body.OptimizeMacros();
            menuType.Methods.Add(mGetMult);

            var mSetBtn = GetMethod(menuType, "SetButtonText", 0);
            mSetBtn.Body.SimplifyMacros();
            var bil = mSetBtn.Body.GetILProcessor();
            var scrapAmtMul = mSetBtn.Body.Instructions.First(i =>
                i.OpCode == OpCodes.Mul &&
                i.Previous != null && i.Previous.OpCode == OpCodes.Ldfld && i.Previous.Operand == fItemAmt);
            bil.InsertAfter(scrapAmtMul, bil.Create(OpCodes.Mul));
            bil.InsertAfter(scrapAmtMul, bil.Create(OpCodes.Call, mGetMult));
            bil.InsertAfter(scrapAmtMul, bil.Create(OpCodes.Ldfld, fScrapToDisplay));
            bil.InsertAfter(scrapAmtMul, bil.Create(OpCodes.Ldarg_0));
            mSetBtn.Body.OptimizeMacros();

            var mScrap = GetMethod(menuType, "Scrap", 0);
            mScrap.Body.SimplifyMacros();
            var sil = mScrap.Body.GetILProcessor();
            var scrapRunMul = mScrap.Body.Instructions.First(i =>
                i.OpCode == OpCodes.Mul &&
                i.Next != null && i.Next.OpCode == OpCodes.Stfld && i.Next.Operand == fItemAmt);
            sil.InsertAfter(scrapRunMul, sil.Create(OpCodes.Mul));
            sil.InsertAfter(scrapRunMul, sil.Create(OpCodes.Call, mGetMult));
            sil.InsertAfter(scrapRunMul, sil.Create(OpCodes.Ldfld, fScrapItem));
            sil.InsertAfter(scrapRunMul, sil.Create(OpCodes.Ldfld, fMenuItem));
            sil.InsertAfter(scrapRunMul, sil.Create(OpCodes.Ldarg_0));
            mScrap.Body.OptimizeMacros();

            Console.WriteLine("Patched HoveringItemMenu::SetButtonText & Scrap (Weapon Scrap x5, repair cost kept vanilla)");
        }

        if (!hasBak && string.Equals(Path.GetFullPath(outPath), Path.GetFullPath(dllPath), StringComparison.OrdinalIgnoreCase)) {
            File.Copy(dllPath, bakPath);
            Console.WriteLine("Created backup: " + bakPath);
        }
        asm.Write(outPath);
        Console.WriteLine("Successfully wrote patched DLL to: " + outPath);
        return 0;
    }
}
