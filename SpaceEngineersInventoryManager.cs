// ============================================================================
//  SPACE ENGINEERS INVENTORY MANAGER
//  Inspired by GOAT Sorter, Isy's Inventory Manager & Automatic LCDs 2
// ============================================================================
//
//  QUICK START:
//  1. Put this script in a Programmable Block and run it (no arguments needed).
//  2. Add tags (listed below) to your block names to configure the system.
//  3. All LCD configuration is done via the LCD's CustomData panel.
//     Just add the tag to the LCD name and the script writes a config template.
//
// ========================= TAG REFERENCE =====================================
//
//  CONTAINER TAGS  (add to cargo container names)
//  -----------------------------------------------------------------------
//  [Ore]           Ores are sorted here
//  [Ingot]         Ingots are sorted here
//  [Component]     Components are sorted here
//  [Ammo]          Ammo magazines are sorted here
//  [Tool]          Tools, weapons, datapads sorted here
//  [Bottle]        O2/H2 bottles stored here (filled bottles return here)
//  [Food]          Medkits, Powerkits sorted here
//  [Overflow]      Fallback if tagged containers are full
//  [Locked]        Container is completely ignored by the script
//  [Hidden]        Container is excluded from item counting / quotas
//  [P:N]           Priority — higher N = items go here first (e.g. [P:10])
//
//  LCD TAGS  (add to LCD Panel names)
//  -----------------------------------------------------------------------
//  [INV:Status]            Inventory overview — all items with counts
//  [INV:Status:Ores]       Filtered to Ores only (combine: Ores Ingots)
//  [INV:Status:1]          Lock to page 1 (no auto-scroll)
//  [INV:Craft]             Auto-crafting targets & assembler activity
//  [INV:Craft:Activity]    Show only assembler activity
//  [INV:Craft:Targets]     Show only craft target progress
//  [INV:Power]             Power & gas management display + config
//  [INV:Log]               Live action log (sorting, crafting, etc.)
//  [INV:Warnings]          Warnings, errors & diagnostics
//  [INV:TagDef]            Custom tag definitions (edit in CustomData)
//  [INV:Loadout:Fighter]   Loadout profile for connected ships
//  [INV:Smelt]             Ore smelting targets & refinery management
//  [INV:Smelt:1]           Lock display to page 1
//
//  CONNECTOR / BLOCK TAGS  (add to connector or machine names)
//  -----------------------------------------------------------------------
//  [NoSort]        On a connector: connected grid won't be sorted
//  [NoManage]      On a connector: connected grid fully excluded
//  [Fuel]          On a connector: auto-fuel docked ship (batteries +
//                  gas tanks). Runs once per dock, resets on undock.
//  [Manual]        On assembler/refinery/reactor/generator: script
//                  won't touch this machine at all
//  [Learn]         On assembler: script learns modded blueprints from
//                  whatever is queued (put a modded item in, script saves it)
//
//  CUSTOM TAGS  (defined via [INV:TagDef] LCD CustomData)
//  -----------------------------------------------------------------------
//  Create your own sort categories. Example: define a tag called "Ammo2"
//  that holds specific ammo types. Then add [Ammo2] to container names.
//  Supports Priority=N so higher-priority tags win conflicts.
//  Item values: 0 = don't sort here, 500 = keep exactly 500,
//               all = sort everything (no limit).
//  Excess above a quota is returned to normal sorting.
//
//  HOW IT WORKS:
//  -----------------------------------------------------------------------
//  - Every cycle: scan blocks -> sort items -> manage machines -> craft
//    -> push loadouts -> fuel ships -> update displays
//  - Reactors get stocked with uranium (even when power management
//    cycles them off, so they're ready when needed)
//  - O2/H2 generators get stocked with ice
//  - Bottles: empty bottles (< 98%) are moved INTO generators to fill.
//    Full bottles (>= 98%) are pulled back to [Bottle] containers.
//  - Power management: battery hysteresis (discharge/auto mode),
//    reactor on/off cycling, H2 engine cycling
//  - Gas management: O2 generators turn off when H2 tanks are full,
//    back on when they drop below threshold
//  - All thresholds configurable via [INV:Power] LCD CustomData
//  - Ship fueling runs once per dock (not every cycle)
//  - Assembler queue management prevents unbounded growth
//  - Fill level % shown in container names (optional)
//  - Ore cycling: refineries spread across all ore types (not all
//    smelting the same thing). Set ingot targets via [INV:Smelt] LCD
//    to prioritize below-target ores. When all targets met, cycles
//    through all available ores evenly.
//
//  COMMANDS  (run with argument):
//  -----------------------------------------------------------------------
//  rescan          Force immediate full rescan of all blocks
//  sort            Trigger sort pass
//  craft           Trigger crafting check
//  loadout:Name    Push a specific loadout profile
//  reset           Full reset — clears learned blueprints and restarts
//
// ========================= CONFIGURATION ====================================
//  Edit the values below to customize the script for your grid.
//  After changing values, recompile the script (Check Code then OK).
// ============================================================================

// --- Container Tags ---
// Change these if you prefer different keywords (e.g. "[O]" instead of "[Ore]").
const string TAG_ORE = "[Ore]";
const string TAG_INGOT = "[Ingot]";
const string TAG_COMPONENT = "[Component]";
const string TAG_AMMO = "[Ammo]";
const string TAG_TOOL = "[Tool]";
const string TAG_BOTTLE = "[Bottle]";
const string TAG_FOOD = "[Food]";
const string TAG_OVERFLOW = "[Overflow]";

// --- LCD Tags ---
const string LCD_TAG_DEF = "[INV:TagDef]";
const string LCD_CRAFT = "[INV:Craft]";
const string LCD_STATUS = "[INV:Status]";
const string LCD_LOADOUT = "[INV:Loadout:";
const string LCD_POWER = "[INV:Power]";
const string LCD_LOG = "[INV:Log]";
const string LCD_WARN = "[INV:Warnings]";
const string LCD_SMELT = "[INV:Smelt]";

// --- Block Tags ---
const string TAG_NO_SORT = "[NoSort]";
const string TAG_NO_MANAGE = "[NoManage]";
const string TAG_MANUAL = "[Manual]";
const string TAG_LEARN = "[Learn]";
const string TAG_FUEL = "[Fuel]";

// --- Exclusion Keywords ---
// Containers with these in their name are skipped during sorting.
string[] LOCKED_KEYWORDS = { "[Locked]", "Control Station", "Control Seat", "Safe Zone" };
// Containers with these are excluded from item counting (crafting quotas).
string[] HIDDEN_KEYWORDS = { "[Hidden]" };

// --- Feature Toggles ---
bool enableReactorHandling = true;      // Stock reactors with uranium
bool enableGeneratorHandling = true;    // Stock O2/H2 generators with ice
bool enableRefineryHandling = true;     // Move refined ingots to containers
bool enableOreCycling = true;           // Auto-cycle ores across refineries
bool enableAutoCrafting = true;         // Auto-craft to meet targets
bool enablePowerManagement = true;      // Battery/reactor/engine hysteresis
bool enableShipFueling = true;          // Auto-fuel docked ships via [Fuel]
bool enableBottleFilling = true;        // Cycle bottles through generators
double bottleSwapMinutes = 5;           // Minutes between bottle rotation cycles

// --- Reactor Settings ---
double uraniumPerLargeReactor = 100;    // Target uranium per large reactor
double uraniumPerSmallReactor = 25;     // Target uranium per small reactor

// --- Generator Settings ---
double icePerLargeGenerator = 100000;   // Target ice per large O2/H2 gen
double icePerSmallGenerator = 20000;    // Target ice per small O2/H2 gen

// --- Ore Cycling Settings ---
double orePerRefinery = 1000;           // Max ore to load per refinery at a time

// --- Performance ---
double maxRuntimeMs = 1.5;             // Max ms per tick before throttling
bool enableAutoThrottle = true;         // Auto-skip ticks when overloaded
double minCycleSeconds = 0.5;           // Min seconds between full cycles

// --- Display ---
bool showFillLevel = true;              // Show (XX.X%) in container names
string defaultFont = "Monospace";       // Default LCD font
float defaultFontSize = 0.65f;          // Default LCD font size
float defaultPadding = 2f;              // Default LCD padding %

// ======================= END OF CONFIGURATION ================================
//         Everything below this line is internal — do not edit!
// =============================================================================

// Built-in type ID constants
const string OB = "MyObjectBuilder_";
const string T_ORE = "Ore";
const string T_INGOT = "Ingot";
const string T_COMP = "Component";
const string T_AMMO = "AmmoMagazine";
const string T_OXYB = "OxygenContainerObject";
const string T_GASB = "GasContainerObject";
const string T_GUN = "PhysicalGunObject";
const string T_PHYS = "PhysicalObject";
const string T_FOOD = "ConsumableItem";
const string T_DATA = "Datapad";
const string BP_PREFIX = OB + "BlueprintDefinition/";

// Built-in category map: TypeId -> tag keyword
static readonly Dictionary<string, string> BUILTIN_CATEGORIES = new Dictionary<string, string> {
    { OB + T_ORE, TAG_ORE },
    { OB + T_INGOT, TAG_INGOT },
    { OB + T_COMP, TAG_COMPONENT },
    { OB + T_AMMO, TAG_AMMO },
    { OB + T_OXYB, TAG_BOTTLE },
    { OB + T_GASB, TAG_BOTTLE },
    { OB + T_GUN, TAG_TOOL },
    { OB + T_PHYS, TAG_TOOL },
    { OB + T_FOOD, TAG_FOOD },
    { OB + T_DATA, TAG_TOOL },
};

// Known blueprint mappings: item SubtypeId -> blueprint definition suffix
static readonly Dictionary<string, string> KNOWN_BLUEPRINTS = new Dictionary<string, string> {
    {"BulletproofGlass", "BulletproofGlass"},
    {"Canvas", "Position0030_Canvas"},
    {"Computer", "ComputerComponent"},
    {"Construction", "ConstructionComponent"},
    {"Detector", "DetectorComponent"},
    {"Display", "Display"},
    {"Explosives", "ExplosivesComponent"},
    {"Girder", "GirderComponent"},
    {"GravityGenerator", "GravityGeneratorComponent"},
    {"InteriorPlate", "InteriorPlate"},
    {"LargeTube", "LargeTube"},
    {"Medical", "MedicalComponent"},
    {"MetalGrid", "MetalGrid"},
    {"Motor", "MotorComponent"},
    {"PowerCell", "PowerCell"},
    {"RadioCommunication", "RadioCommunicationComponent"},
    {"Reactor", "ReactorComponent"},
    {"SmallTube", "SmallTube"},
    {"SolarCell", "SolarCell"},
    {"SteelPlate", "SteelPlate"},
    {"Superconductor", "Superconductor"},
    {"Thrust", "ThrustComponent"},
    {"Medkit", "Position0021_Medkit"},
    {"Powerkit", "Position0022_Powerkit"},
    {"NATO_25x184mm", "Position0080_NATO_25x184mmMagazine"},
    {"Missile200mm", "Position0100_Missile200mm"},
    {"AutocannonClip", "Position0090_AutocannonClip"},
    {"LargeCalibreAmmo", "Position0120_LargeCalibreAmmo"},
    {"MediumCalibreAmmo", "Position0110_MediumCalibreAmmo"},
    {"LargeRailgunAmmo", "Position0140_LargeRailgunAmmo"},
    {"SmallRailgunAmmo", "Position0130_SmallRailgunAmmo"},
    {"SemiAutoPistolMagazine", "Position0010_SemiAutoPistolMagazine"},
    {"ElitePistolMagazine", "Position0030_ElitePistolMagazine"},
    {"FullAutoPistolMagazine", "Position0020_FullAutoPistolMagazine"},
    {"AutomaticRifleGun_Mag_20rd", "Position0040_AutomaticRifleGun_Mag_20rd"},
    {"RapidFireAutomaticRifleGun_Mag_50rd", "Position0050_RapidFireAutomaticRifleGun_Mag_50rd"},
    {"PreciseAutomaticRifleGun_Mag_5rd", "Position0060_PreciseAutomaticRifleGun_Mag_5rd"},
    {"UltimateAutomaticRifleGun_Mag_30rd", "Position0070_UltimateAutomaticRifleGun_Mag_30rd"},
    {"OxygenBottle", "Position0010_OxygenBottle"},
    {"HydrogenBottle", "Position0020_HydrogenBottle"},
    {"AngleGrinderItem", "Position0010_AngleGrinder"},
    {"AngleGrinder2Item", "Position0020_AngleGrinder2"},
    {"AngleGrinder3Item", "Position0030_AngleGrinder3"},
    {"AngleGrinder4Item", "Position0040_AngleGrinder4"},
    {"HandDrillItem", "Position0050_HandDrill"},
    {"HandDrill2Item", "Position0060_HandDrill2"},
    {"HandDrill3Item", "Position0070_HandDrill3"},
    {"HandDrill4Item", "Position0080_HandDrill4"},
    {"WelderItem", "Position0090_Welder"},
    {"Welder2Item", "Position0100_Welder2"},
    {"Welder3Item", "Position0110_Welder3"},
    {"Welder4Item", "Position0120_Welder4"},
    {"AutomaticRifleItem", "Position0040_AutomaticRifle"},
    {"RapidFireAutomaticRifleItem", "Position0050_RapidFireAutomaticRifle"},
    {"PreciseAutomaticRifleItem", "Position0060_PreciseAutomaticRifle"},
    {"UltimateAutomaticRifleItem", "Position0070_UltimateAutomaticRifle"},
    {"SemiAutoPistolItem", "Position0010_SemiAutoPistol"},
    {"FullAutoPistolItem", "Position0020_FullAutoPistol"},
    {"ElitePistolItem", "Position0030_EliteAutoPistol"},
    {"BasicHandHeldLauncherItem", "Position0080_BasicHandHeldLauncher"},
    {"AdvancedHandHeldLauncherItem", "Position0090_AdvancedHandHeldLauncher"},
};

// Friendly display names extracted from Automatic LCDs 2 by MMaster
static readonly Dictionary<string, string> DISPLAY_NAMES = new Dictionary<string, string> {
    // Components
    {"Construction", "Construction Comp."},
    {"MetalGrid", "Metal Grid"},
    {"InteriorPlate", "Interior Plate"},
    {"SteelPlate", "Steel Plate"},
    {"Girder", "Girder"},
    {"SmallTube", "Small Tube"},
    {"LargeTube", "Large Tube"},
    {"Motor", "Motor"},
    {"Display", "Display"},
    {"BulletproofGlass", "Bulletproof Glass"},
    {"Computer", "Computer"},
    {"Reactor", "Reactor Comp."},
    {"Thrust", "Thruster Comp."},
    {"GravityGenerator", "Gravity Gen. Comp."},
    {"Medical", "Medical Comp."},
    {"RadioCommunication", "Radio-comm Comp."},
    {"Detector", "Detector Comp."},
    {"Explosives", "Explosives"},
    {"SolarCell", "Solar Cell"},
    {"PowerCell", "Power Cell"},
    {"Superconductor", "Superconductor"},
    {"Canvas", "Canvas"},
    {"ZoneChip", "Zone Chip"},
    // Ammo
    {"NATO_25x184mm", "Gatling Ammo"},
    {"Missile200mm", "Rockets"},
    {"AutocannonClip", "Autocannon Mag"},
    {"MediumCalibreAmmo", "Assault Cannon Shell"},
    {"LargeCalibreAmmo", "Artillery Shell"},
    {"SmallRailgunAmmo", "Small Railgun Sabot"},
    {"LargeRailgunAmmo", "Large Railgun Sabot"},
    {"SemiAutoPistolMagazine", "S-10 Mag"},
    {"ElitePistolMagazine", "S-10E Mag"},
    {"FullAutoPistolMagazine", "S-20A Mag"},
    {"AutomaticRifleGun_Mag_20rd", "MR-20 Mag"},
    {"RapidFireAutomaticRifleGun_Mag_50rd", "MR-50A Mag"},
    {"PreciseAutomaticRifleGun_Mag_5rd", "MR-8P Mag"},
    {"UltimateAutomaticRifleGun_Mag_30rd", "MR-30E Mag"},
    // Tools & Weapons
    {"AngleGrinderItem", "Angle Grinder"},
    {"AngleGrinder2Item", "Enh. Grinder"},
    {"AngleGrinder3Item", "Prof. Grinder"},
    {"AngleGrinder4Item", "Elite Grinder"},
    {"HandDrillItem", "Hand Drill"},
    {"HandDrill2Item", "Enh. Drill"},
    {"HandDrill3Item", "Prof. Drill"},
    {"HandDrill4Item", "Elite Drill"},
    {"WelderItem", "Welder"},
    {"Welder2Item", "Enh. Welder"},
    {"Welder3Item", "Prof. Welder"},
    {"Welder4Item", "Elite Welder"},
    {"AutomaticRifleItem", "MR-20 Rifle"},
    {"RapidFireAutomaticRifleItem", "MR-50A Rifle"},
    {"PreciseAutomaticRifleItem", "MR-8P Rifle"},
    {"UltimateAutomaticRifleItem", "MR-30E Rifle"},
    {"SemiAutoPistolItem", "S-10 Pistol"},
    {"FullAutoPistolItem", "S-20A Pistol"},
    {"ElitePistolItem", "S-10E Pistol"},
    {"BasicHandHeldLauncherItem", "RO-1 Launcher"},
    {"AdvancedHandHeldLauncherItem", "PRO-1 Launcher"},
    // Bottles
    {"OxygenBottle", "Oxygen Bottle"},
    {"HydrogenBottle", "Hydrogen Bottle"},
    // Consumables
    {"Medkit", "Medkit"},
    {"Powerkit", "Powerkit"},
    // Ingots (special)
    {"Scrap", "Scrap Metal"},
};

// ======================== CORE FIELDS ========================================

// Coroutine for main work loop
IEnumerator<bool> mainRoutine;
int throttleSkip = 0;

// Block lists (rebuilt each cycle)
List<IMyTerminalBlock> allBlocks = new List<IMyTerminalBlock>();
List<IMyTerminalBlock> inventoryBlocks = new List<IMyTerminalBlock>();
Dictionary<string, List<IMyTerminalBlock>> taggedContainers = new Dictionary<string, List<IMyTerminalBlock>>();
List<IMyTerminalBlock> overflowContainers = new List<IMyTerminalBlock>();
List<IMyAssembler> assemblers = new List<IMyAssembler>();
List<IMyRefinery> refineries = new List<IMyRefinery>();
List<IMyReactor> reactors = new List<IMyReactor>();
List<IMyGasGenerator> generators = new List<IMyGasGenerator>();
List<IMyShipConnector> connectors = new List<IMyShipConnector>();
List<IMyTextPanel> allPanels = new List<IMyTextPanel>();
List<IMyBatteryBlock> batteries = new List<IMyBatteryBlock>();
List<IMyTerminalBlock> hydrogenEngines = new List<IMyTerminalBlock>();
List<IMyAssembler> learningAssemblers = new List<IMyAssembler>();
List<IMyGasTank> gasTanks = new List<IMyGasTank>();

// Power management state (hysteresis)
bool powerDischargeMode = false;
double powerUpperThreshold = 95;
double powerLowerThreshold = 80;
bool managePowerReactors = true;
bool managePowerHydroEngines = true;

// Gas management state (hysteresis)
bool gasStockpileMode = false;
double gasUpperThreshold = 95;
double gasLowerThreshold = 80;
bool manageGasGenerators = true;

// Excluded grids
HashSet<IMyCubeGrid> noSortGrids = new HashSet<IMyCubeGrid>();
HashSet<IMyCubeGrid> noManageGrids = new HashSet<IMyCubeGrid>();

// Item database
Dictionary<MyItemType, ItemInfo> itemDb = new Dictionary<MyItemType, ItemInfo>();
Dictionary<string, MyDefinitionId> blueprintMap = new Dictionary<string, MyDefinitionId>();

// Custom tags from [INV:TagDef] LCD — value: -1 = all/unlimited, >0 = quota amount
Dictionary<string, Dictionary<MyItemType, double>> customTags = new Dictionary<string, Dictionary<MyItemType, double>>();
Dictionary<string, string> customNames = new Dictionary<string, string>();
Dictionary<string, int> customTagPriorities = new Dictionary<string, int>();

// Crafting targets from [INV:Craft] LCD
Dictionary<MyItemType, double> craftTargets = new Dictionary<MyItemType, double>();

// Ingot smelting targets from [INV:Smelt] LCD
Dictionary<MyItemType, double> ingotTargets = new Dictionary<MyItemType, double>();
int oreRotationIndex = 0;

// Global item counts
Dictionary<MyItemType, double> globalCounts = new Dictionary<MyItemType, double>();

// Loadout profiles: profileName -> { blockTypeHint -> { itemType -> amount } }
Dictionary<string, Dictionary<string, Dictionary<MyItemType, double>>> loadoutProfiles =
    new Dictionary<string, Dictionary<string, Dictionary<MyItemType, double>>>();

// Fueling state
HashSet<long> fueledConnectors = new HashSet<long>();

// Bottle rotation state
DateTime lastBottleSwap = DateTime.MinValue;

// Blueprint learning state — tracks last active blueprint per [Learn] assembler
Dictionary<long, MyDefinitionId> lastLearnBp = new Dictionary<long, MyDefinitionId>();

// Logging
List<string> actionLog = new List<string>();
List<string> warnings = new List<string>();
List<string> persistentWarnings = new List<string>();
string statusText = "Initializing...";
int stepIndex = 0;

// ======================== CONSTRUCTOR ========================================

Program() {
    Runtime.UpdateFrequency = UpdateFrequency.Update1;
    LoadBlueprintMap();
    PrePopulateItemDb();
    mainRoutine = RunCycle();
}

void PrePopulateItemDb() {
    // Components
    string[] comps = { "BulletproofGlass","Canvas","Computer","Construction","Detector","Display",
        "Explosives","Girder","GravityGenerator","InteriorPlate","LargeTube","Medical","MetalGrid",
        "Motor","PowerCell","RadioCommunication","Reactor","SmallTube","SolarCell","SteelPlate",
        "Superconductor","Thrust","ZoneChip" };
    foreach (var s in comps) { var t = new MyItemType(OB+T_COMP,s); itemDb[t] = new ItemInfo(t); }
    // Ammo
    string[] ammo = { "NATO_25x184mm","Missile200mm","AutocannonClip","MediumCalibreAmmo",
        "LargeCalibreAmmo","SmallRailgunAmmo","LargeRailgunAmmo","SemiAutoPistolMagazine",
        "ElitePistolMagazine","FullAutoPistolMagazine","AutomaticRifleGun_Mag_20rd",
        "RapidFireAutomaticRifleGun_Mag_50rd","PreciseAutomaticRifleGun_Mag_5rd",
        "UltimateAutomaticRifleGun_Mag_30rd" };
    foreach (var s in ammo) { var t = new MyItemType(OB+T_AMMO,s); itemDb[t] = new ItemInfo(t); }
    // Tools & Weapons
    string[] guns = { "AngleGrinderItem","AngleGrinder2Item","AngleGrinder3Item","AngleGrinder4Item",
        "HandDrillItem","HandDrill2Item","HandDrill3Item","HandDrill4Item",
        "WelderItem","Welder2Item","Welder3Item","Welder4Item",
        "AutomaticRifleItem","RapidFireAutomaticRifleItem","PreciseAutomaticRifleItem",
        "UltimateAutomaticRifleItem","SemiAutoPistolItem","FullAutoPistolItem","ElitePistolItem",
        "BasicHandHeldLauncherItem","AdvancedHandHeldLauncherItem" };
    foreach (var s in guns) { var t = new MyItemType(OB+T_GUN,s); itemDb[t] = new ItemInfo(t); }
    // Bottles
    itemDb[new MyItemType(OB+T_OXYB,"OxygenBottle")] = new ItemInfo(new MyItemType(OB+T_OXYB,"OxygenBottle"));
    itemDb[new MyItemType(OB+T_GASB,"HydrogenBottle")] = new ItemInfo(new MyItemType(OB+T_GASB,"HydrogenBottle"));
    // Consumables
    foreach (var s in new[]{ "Medkit","Powerkit" }) { var t = new MyItemType(OB+T_FOOD,s); itemDb[t] = new ItemInfo(t); }
    // Ores
    foreach (var s in new[]{ "Iron","Nickel","Cobalt","Silicon","Silver","Gold","Platinum","Uranium","Magnesium","Stone","Ice","Scrap" }) {
        var t = new MyItemType(OB+T_ORE,s); itemDb[t] = new ItemInfo(t);
    }
    // Ingots
    foreach (var s in new[]{ "Iron","Nickel","Cobalt","Silicon","Silver","Gold","Platinum","Uranium","Magnesium","Stone" }) {
        var t = new MyItemType(OB+T_INGOT,s); itemDb[t] = new ItemInfo(t);
    }
}

void LoadBlueprintMap() {
    // Load known blueprints
    foreach (var kv in KNOWN_BLUEPRINTS) {
        MyDefinitionId bpId;
        if (MyDefinitionId.TryParse(BP_PREFIX + kv.Value, out bpId)) {
            blueprintMap[kv.Key] = bpId;
        }
    }
    // Load saved blueprints from Storage
    if (!string.IsNullOrEmpty(Storage)) {
        var lines = Storage.Split('\n');
        foreach (var line in lines) {
            var parts = line.Split('|');
            if (parts.Length == 2) {
                MyDefinitionId bpId;
                if (MyDefinitionId.TryParse(parts[1], out bpId)) {
                    blueprintMap[parts[0]] = bpId;
                }
            }
        }
    }
}

void Save() {
    // Persist learned blueprints
    var sb = new System.Text.StringBuilder();
    foreach (var kv in blueprintMap) {
        sb.AppendLine(kv.Key + "|" + kv.Value.ToString());
    }
    Storage = sb.ToString().TrimEnd();
}

// ======================== MAIN ENTRY =========================================

void Main(string argument, UpdateType updateSource) {
    if (!string.IsNullOrEmpty(argument)) {
        HandleCommand(argument);
        return;
    }

    // Auto-throttle: skip ticks if runtime is too high
    if (enableAutoThrottle && throttleSkip > 0) {
        throttleSkip--;
        return;
    }

    // Advance coroutine — process as many steps as budget allows
    if (mainRoutine != null) {
        int steps = 0;
        while (steps < 5000) {
            bool hasMore = false;
            try {
                hasMore = mainRoutine.MoveNext();
            } catch (Exception e) {
                Log("ERROR: " + e.Message);
                mainRoutine.Dispose();
                mainRoutine = RunCycle();
                break;
            }
            if (!hasMore) {
                mainRoutine.Dispose();
                mainRoutine = RunCycle();
                break;
            }
            steps++;
            // Check budget AFTER each step so heavy phases can finish their chunk
            if (Runtime.CurrentInstructionCount > 45000) break;
        }
    }

    // Auto-throttle calculation
    if (enableAutoThrottle && Runtime.LastRunTimeMs > maxRuntimeMs) {
        throttleSkip = (int)(Runtime.LastRunTimeMs / maxRuntimeMs) + 1;
    }

    UpdateEcho();
}

void HandleCommand(string cmd) {
    cmd = cmd.Trim().ToLower();
    if (cmd == "rescan") {
        mainRoutine?.Dispose();
        mainRoutine = RunCycle();
        Log("Forced rescan.");
    } else if (cmd == "sort") {
        Log("Sort triggered.");
    } else if (cmd == "craft") {
        Log("Craft check triggered.");
    } else if (cmd.StartsWith("loadout:")) {
        string profile = cmd.Substring(8);
        Log("Loadout push triggered: " + profile);
    } else if (cmd == "reset") {
        Storage = "";
        blueprintMap.Clear();
        LoadBlueprintMap();
        itemDb.Clear();
        mainRoutine?.Dispose();
        mainRoutine = RunCycle();
        Log("Full reset.");
    }
}

void UpdateEcho() {
    Echo("=== Inventory Manager ===");
    Echo("Step: " + stepIndex + " | " + statusText);
    Echo("Blocks: " + inventoryBlocks.Count + " | Items tracked: " + itemDb.Count);
    Echo("Instructions: " + Runtime.CurrentInstructionCount + "/" + Runtime.MaxInstructionCount);
    Echo("Runtime: " + Math.Round(Runtime.LastRunTimeMs, 3) + "ms");
    if (warnings.Count > 0) {
        Echo("\nWarnings:");
        for (int i = 0; i < Math.Min(warnings.Count, 5); i++)
            Echo("  ! " + warnings[i]);
    }
}

// ======================== MAIN COROUTINE =====================================

IEnumerator<bool> RunCycle() {
    while (true) {
        DateTime cycleStart = DateTime.UtcNow;
        // Persist last cycle's warnings before clearing
        if (warnings.Count > 0) {
            persistentWarnings.Clear();
            persistentWarnings.AddRange(warnings);
        }
        warnings.Clear();

        // --- Scan + Count + Tags (all fast, no yields) ---
        stepIndex = 1;
        statusText = "Scanning";
        ScanConnectors();
        ScanBlocks();
        CountAllItems();
        ReadCustomTags();
        RescanCustomTagContainers();
        if (learningAssemblers.Count > 0) LearnFromAssemblers();
        yield return true;

        // --- Sort items (heavy — yields internally) ---
        stepIndex = 2;
        statusText = "Sorting";
        var sortRoutine = SortItems();
        while (sortRoutine.MoveNext()) {
            if (BudgetExceeded()) yield return true;
        }

        // --- Machine management + learning + power (all fast) ---
        stepIndex = 3;
        statusText = "Managing";
        if (enableReactorHandling) ManageReactors();
        if (enableGeneratorHandling) ManageGenerators();
        if (enableRefineryHandling) {
            var refRoutine = ManageRefineries();
            while (refRoutine.MoveNext()) {
                if (BudgetExceeded()) yield return true;
            }
        }
        if (enableOreCycling) {
            ReadSmeltTargets();
            var oreRoutine = ManageOreCycling();
            while (oreRoutine.MoveNext()) {
                if (BudgetExceeded()) yield return true;
            }
        }
        if (enableBottleFilling) ManageBottles();
        if (enablePowerManagement) { ReadPowerConfig(); ManagePower(); ManageGas(); }

        // --- Auto-Crafting (moderate) ---
        stepIndex = 4;
        statusText = "Crafting";
        if (enableAutoCrafting) {
            ReadCraftTargets();
            var craftRoutine = RunAutoCrafting();
            while (craftRoutine.MoveNext()) {
                if (BudgetExceeded()) yield return true;
            }
        }

        // --- Loadouts + Fueling (moderate) ---
        stepIndex = 5;
        statusText = "Loadouts";
        ReadLoadoutProfiles();
        var loadRoutine = ProcessLoadouts();
        while (loadRoutine.MoveNext()) {
            if (BudgetExceeded()) yield return true;
        }
        if (enableShipFueling) {
            var fuelRoutine = FuelConnectedShips();
            while (fuelRoutine.MoveNext()) {
                if (BudgetExceeded()) yield return true;
            }
        }

        // --- Displays + Fill Levels ---
        stepIndex = 6;
        statusText = "Displays";
        var displayRoutine = UpdateDisplays();
        while (displayRoutine.MoveNext()) {
            if (BudgetExceeded()) yield return true;
        }
        if (showFillLevel) UpdateFillLevels();
        yield return true;

        // Wait for minimum cycle time
        stepIndex = 0;
        statusText = "Idle";
        while ((DateTime.UtcNow - cycleStart).TotalSeconds < minCycleSeconds) {
            yield return true;
        }
    }
}

bool BudgetExceeded(int limit = 40000) {
    return Runtime.CurrentInstructionCount > limit;
}

// ======================== BLOCK SCANNING =====================================

void ScanConnectors() {
    noSortGrids.Clear();
    noManageGrids.Clear();
    connectors.Clear();

    GridTerminalSystem.GetBlocksOfType(connectors);
    foreach (var conn in connectors) {
        if (conn.Status != MyShipConnectorStatus.Connected) continue;
        if (conn.OtherConnector == null) continue;

        bool noSort = conn.CustomName.Contains(TAG_NO_SORT) ||
                      conn.OtherConnector.CustomName.Contains(TAG_NO_SORT);
        bool noManage = conn.CustomName.Contains(TAG_NO_MANAGE) ||
                        conn.OtherConnector.CustomName.Contains(TAG_NO_MANAGE);

        if (noSort) {
            var otherGrid = conn.OtherConnector.CubeGrid;
            if (otherGrid != Me.CubeGrid) noSortGrids.Add(otherGrid);
            else noSortGrids.Add(conn.CubeGrid);
        }
        if (noManage) {
            var otherGrid = conn.OtherConnector.CubeGrid;
            if (otherGrid != Me.CubeGrid) noManageGrids.Add(otherGrid);
            else noManageGrids.Add(conn.CubeGrid);
        }
    }
}

void ScanBlocks() {
    allBlocks.Clear();
    inventoryBlocks.Clear();
    taggedContainers.Clear();
    overflowContainers.Clear();
    assemblers.Clear();
    refineries.Clear();
    reactors.Clear();
    generators.Clear();
    allPanels.Clear();
    batteries.Clear();
    hydrogenEngines.Clear();
    learningAssemblers.Clear();
    gasTanks.Clear();

    GridTerminalSystem.GetBlocksOfType<IMyTerminalBlock>(allBlocks, b => b.HasInventory || b is IMyTextPanel);

    foreach (var block in allBlocks) {
        // Skip blocks on excluded grids
        if (noManageGrids.Contains(block.CubeGrid)) continue;

        // Collect panels (even from no-sort grids, for display purposes)
        if (block is IMyTextPanel && block.IsSameConstructAs(Me)) {
            allPanels.Add(block as IMyTextPanel);
        }

        if (!block.HasInventory) continue;

        // Skip locked containers
        if (IsLocked(block)) continue;

        // Skip blocks on no-sort grids (except reactors/generators which still get managed)
        bool onNoSortGrid = noSortGrids.Contains(block.CubeGrid);
        if (onNoSortGrid && !(block is IMyReactor) && !(block is IMyGasGenerator)) continue;

        inventoryBlocks.Add(block);
        string name = block.CustomName;

        // Categorize into tagged container lists
        string[] allTags = { TAG_ORE, TAG_INGOT, TAG_COMPONENT, TAG_AMMO, TAG_TOOL, TAG_BOTTLE, TAG_FOOD };
        foreach (var tag in allTags) {
            if (name.Contains(tag)) {
                if (!taggedContainers.ContainsKey(tag))
                    taggedContainers[tag] = new List<IMyTerminalBlock>();
                taggedContainers[tag].Add(block);
            }
        }

        // Overflow containers
        if (name.Contains(TAG_OVERFLOW)) overflowContainers.Add(block);

        // Machine lists
        if (block is IMyAssembler && !name.Contains(TAG_MANUAL) && block.IsSameConstructAs(Me)) {
            if (name.Contains(TAG_LEARN))
                learningAssemblers.Add(block as IMyAssembler);
            else
                assemblers.Add(block as IMyAssembler);
        }
        if (block is IMyRefinery && !name.Contains(TAG_MANUAL) && block.IsSameConstructAs(Me))
            refineries.Add(block as IMyRefinery);
        if (block is IMyReactor && !name.Contains(TAG_MANUAL) && block.IsSameConstructAs(Me))
            reactors.Add(block as IMyReactor);
        if (block is IMyGasGenerator && !name.Contains(TAG_MANUAL) && block.IsSameConstructAs(Me))
            generators.Add(block as IMyGasGenerator);
    }

    // Batteries (separate scan — they don't have traditional inventory)
    var tempBat = new List<IMyBatteryBlock>();
    GridTerminalSystem.GetBlocksOfType(tempBat, b => b.IsSameConstructAs(Me)
        && !noManageGrids.Contains(b.CubeGrid) && !b.CustomName.Contains(TAG_MANUAL));
    batteries.AddRange(tempBat);

    // Hydrogen engines (IMyPowerProducer with HydrogenEngine subtype)
    var tempProd = new List<IMyPowerProducer>();
    GridTerminalSystem.GetBlocksOfType(tempProd, b => b.IsSameConstructAs(Me)
        && !noManageGrids.Contains(b.CubeGrid) && !b.CustomName.Contains(TAG_MANUAL)
        && b.BlockDefinition.SubtypeId.Contains("HydrogenEngine"));
    foreach (var p in tempProd) hydrogenEngines.Add(p);

    // Gas tanks (for bottle filling)
    var tempTanks = new List<IMyGasTank>();
    GridTerminalSystem.GetBlocksOfType(tempTanks, b => b.IsSameConstructAs(Me)
        && !noManageGrids.Contains(b.CubeGrid) && !b.CustomName.Contains(TAG_MANUAL));
    gasTanks.AddRange(tempTanks);

    // Sort tagged containers by priority
    foreach (var kv in taggedContainers) {
        kv.Value.Sort((a, b) => GetPriority(b).CompareTo(GetPriority(a)));
    }
}

void RescanCustomTagContainers() {
    foreach (var block in inventoryBlocks) {
        string name = block.CustomName;
        foreach (var customTag in customTags.Keys) {
            string bracket = "[" + customTag + "]";
            if (name.Contains(bracket)) {
                if (!taggedContainers.ContainsKey(bracket))
                    taggedContainers[bracket] = new List<IMyTerminalBlock>();
                if (!taggedContainers[bracket].Contains(block))
                    taggedContainers[bracket].Add(block);
            }
        }
    }
    // Sort any newly added custom tag containers
    foreach (var kv in taggedContainers) {
        kv.Value.Sort((a, b) => GetPriority(b).CompareTo(GetPriority(a)));
    }
}

bool IsLocked(IMyTerminalBlock block) {
    string name = block.CustomName;
    foreach (var kw in LOCKED_KEYWORDS) {
        if (name.Contains(kw)) return true;
    }
    return false;
}

bool IsHidden(IMyTerminalBlock block) {
    string name = block.CustomName;
    foreach (var kw in HIDDEN_KEYWORDS) {
        if (name.Contains(kw)) return true;
    }
    return false;
}

int GetPriority(IMyTerminalBlock block) {
    // Parse [P:N] from block name
    string name = block.CustomName;
    int idx = name.IndexOf("[P:");
    if (idx < 0) return 0;
    string sub = name.Substring(idx + 3);
    int end = sub.IndexOf(']');
    if (end < 0) return 0;
    int priority;
    if (int.TryParse(sub.Substring(0, end), out priority)) return priority;
    return 0;
}

// ======================== CUSTOM TAGS ========================================

void ReadCustomTags() {
    customTags.Clear();
    customNames.Clear();
    customTagPriorities.Clear();
    foreach (var panel in allPanels) {
        if (!panel.CustomName.Contains(LCD_TAG_DEF)) continue;

        string data = panel.CustomData;
        if (string.IsNullOrWhiteSpace(data) || !data.Contains("=")) {
            InitTagDefPanel(panel);
            continue;
        }

        string currentSection = null;
        var lines = data.Split('\n');
        foreach (var rawLine in lines) {
            string line = rawLine.Trim();
            if (line.StartsWith("#") || string.IsNullOrEmpty(line)) continue;

            if (line.StartsWith("[") && line.EndsWith("]")) {
                currentSection = line.Substring(1, line.Length - 2);
                if (currentSection.StartsWith("Tag:")) {
                    string tagName = currentSection.Substring(4);
                    if (!customTags.ContainsKey(tagName))
                        customTags[tagName] = new Dictionary<MyItemType, double>();
                }
                continue;
            }
            if (currentSection == null || !line.Contains("=")) continue;

            var parts = line.Split(new char[]{'='}, 2);
            if (parts.Length != 2) continue;
            string key = parts[0].Trim();
            string val = parts[1].Trim();

            if (currentSection == "Rename") {
                if (!string.IsNullOrEmpty(val)) customNames[key] = val;
        } else if (currentSection.StartsWith("Tag:")) {
                string tagName = currentSection.Substring(4);
                if (key.ToLower() == "priority") {
                    int pri;
                    if (int.TryParse(val, out pri))
                        customTagPriorities[tagName] = pri;
                    continue;
                }
                // Parse value: 0/false = skip, true/all = unlimited, number > 0 = quota
                string valLower = val.ToLower();
                double quota = -1;
                bool include = false;
                if (valLower == "true" || valLower == "all") {
                    include = true;
                    quota = -1; // unlimited
                } else {
                    double parsed;
                    if (double.TryParse(val, out parsed) && parsed > 0) {
                        include = true;
                        quota = parsed;
                    }
                }
                if (include) {
                    // Match by display name, SubtypeId, or full TypeId/SubtypeId
                    bool matched = false;
                    foreach (var dbKv in itemDb) {
                        if (dbKv.Value.displayName == key || dbKv.Key.SubtypeId == key) {
                            customTags[tagName][dbKv.Key] = quota;
                            matched = true;
                            break;
                        }
                    }
                    if (!matched && key.Contains("/")) {
                        int slash = key.IndexOf('/');
                        var itemType = new MyItemType(key.Substring(0, slash), key.Substring(slash + 1));
                        customTags[tagName][itemType] = quota;
                    }
                }
            }
        }
    }

    // Initialize Status panel CustomData if empty
    foreach (var panel in allPanels) {
        if (GetLcdFilter(panel.CustomName, "[INV:Status") == null) continue;
        if (string.IsNullOrWhiteSpace(panel.CustomData)) {
            InitStatusPanel(panel);
        }
    }

    // Read [Rename] sections from Status and Craft panels
    foreach (var panel in allPanels) {
        if (panel.CustomName.Contains(LCD_TAG_DEF)) continue;
        string data = panel.CustomData;
        if (string.IsNullOrWhiteSpace(data) || !data.Contains("[Rename]")) continue;
        bool inRename = false;
        foreach (var rawLine in data.Split('\n')) {
            string line = rawLine.Trim();
            if (line == "[Rename]") { inRename = true; continue; }
            if (line.StartsWith("[")) { inRename = false; continue; }
            if (!inRename || line.StartsWith("#") || !line.Contains("=")) continue;
            var parts = line.Split(new char[]{'='}, 2);
            if (parts.Length == 2 && !string.IsNullOrEmpty(parts[1].Trim()))
                customNames[parts[0].Trim()] = parts[1].Trim();
        }
    }
}

void InitTagDefPanel(IMyTextPanel panel) {
    var sb = new System.Text.StringBuilder();
    sb.AppendLine("# Custom Tag Definitions");
    sb.AppendLine("# 1. Change [Tag:ExampleTag] to [Tag:YourName]");
    sb.AppendLine("# 2. Set item amounts (see below)");
    sb.AppendLine("# 3. Add [YourName] to a container's name");
    sb.AppendLine("#");
    sb.AppendLine("# VALUES:");
    sb.AppendLine("#   0       = don't sort this item here");
    sb.AppendLine("#   500     = keep exactly 500 in [YourName] containers");
    sb.AppendLine("#   all     = sort ALL of this item here (no limit)");
    sb.AppendLine("# Excess above the quota is sent back to normal sorting.");
    sb.AppendLine("");
    sb.AppendLine("[Tag:ExampleTag]");
    sb.AppendLine("# Priority: higher number = this tag wins over lower ones");
    sb.AppendLine("Priority=0");

    // List all known items using friendly display names
    var categories = new SortedDictionary<string, List<string>>();
    foreach (var kv in itemDb) {
        string cat = kv.Value.category;
        if (!categories.ContainsKey(cat))
            categories[cat] = new List<string>();
        categories[cat].Add(kv.Value.displayName + "=0");
    }
    foreach (var kv in categories) {
        sb.AppendLine("# --- " + kv.Key + " ---");
        kv.Value.Sort();
        foreach (var item in kv.Value) sb.AppendLine(item);
    }
    sb.AppendLine("");
    sb.AppendLine("[Rename]");
    sb.AppendLine("# Rename items on displays: SubtypeId=Custom Name");
    sb.AppendLine("# SteelPlate=Thick Steel");
    sb.AppendLine("# Computer=Main CPU");
    panel.CustomData = sb.ToString();
}

// ======================== ITEM COUNTING ======================================

void CountAllItems() {
    globalCounts.Clear();

    foreach (var block in inventoryBlocks) {
        if (IsHidden(block)) continue;

        for (int invIdx = 0; invIdx < block.InventoryCount; invIdx++) {
            var inv = block.GetInventory(invIdx);
            var items = new List<MyInventoryItem>();
            inv.GetItems(items);

            foreach (var item in items) {
                // Register new items
                if (!itemDb.ContainsKey(item.Type)) {
                    itemDb[item.Type] = new ItemInfo(item.Type);
                    Log("Discovered: " + item.Type.SubtypeId + " (" + item.Type.TypeId.Replace(OB, "") + ")");
                }

                double amount = (double)item.Amount;
                if (globalCounts.ContainsKey(item.Type))
                    globalCounts[item.Type] += amount;
                else
                    globalCounts[item.Type] = amount;
            }
        }
    }
}

double GetGlobalCount(MyItemType type) {
    double val;
    globalCounts.TryGetValue(type, out val);
    return val;
}

double GetItemAmount(MyItemType type, IMyTerminalBlock block, int invIdx = 0) {
    return (double)block.GetInventory(invIdx).GetItemAmount(type);
}

// ======================== SORTING ============================================

IEnumerator<bool> SortItems() {
    int ops = 0;

    foreach (var block in inventoryBlocks) {
        if (block is IMyReactor || block is IMyGasGenerator) continue;
        if (block is IMyRefinery) continue; // Don't pull from refineries during sorting

        // Check if block is a tagged container
        bool isTaggedContainer = false;
        foreach (var kv in taggedContainers) {
            if (kv.Value.Contains(block)) { isTaggedContainer = true; break; }
        }

        int invCount = block.InventoryCount;
        for (int invIdx = 0; invIdx < invCount; invIdx++) {
            // For assemblers, only sort from output inventory
            if (block is IMyAssembler) {
                var asm = block as IMyAssembler;
                if (asm.Mode == MyAssemblerMode.Assembly && invIdx == 0) continue;
                if (asm.Mode == MyAssemblerMode.Disassembly && invIdx == 1) continue;
            }

            var inv = block.GetInventory(invIdx);
            var items = new List<MyInventoryItem>();
            inv.GetItems(items);

            for (int i = items.Count - 1; i >= 0; i--) {
                var item = items[i];

                // --- Custom tag quota: handle items IN custom tag containers ---
                if (isTaggedContainer) {
                    string ownerTag = GetItemOwnerCustomTag(block, item.Type);
                    if (ownerTag != null) {
                        double quota;
                        if (customTags[ownerTag].TryGetValue(item.Type, out quota)) {
                            if (quota < 0) continue; // unlimited — item belongs here

                            // Over quota? Move only the excess to built-in destination
                            double totalInTag = GetCustomTagFillAmount(ownerTag, item.Type);
                            double excess = totalInTag - quota;
                            if (excess < 0.5) continue; // within quota

                            double toMove = Math.Min(excess, (double)item.Amount);
                            string builtinTag = null;
                            BUILTIN_CATEGORIES.TryGetValue(item.Type.TypeId, out builtinTag);
                            bool movedExcess = false;

                            if (builtinTag != null && taggedContainers.ContainsKey(builtinTag)) {
                                foreach (var dest in taggedContainers[builtinTag]) {
                                    if (dest == block) continue;
                                    var destInv = dest.GetInventory(0);
                                    if (!inv.CanTransferItemTo(destInv, item.Type)) continue;
                                    if (!destInv.CanItemsBeAdded(1, item.Type)) continue;
                                    if (inv.TransferItemTo(destInv, i, null, true, (VRage.MyFixedPoint)toMove)) {
                                        Log("Quota excess: " + GetDisplayName(item.Type) + " x" + FormatNumber(toMove) + " -> " + dest.CustomName);
                                        movedExcess = true;
                                        break;
                                    }
                                }
                            }
                            if (!movedExcess) {
                                foreach (var dest in overflowContainers) {
                                    if (dest == block) continue;
                                    var destInv = dest.GetInventory(0);
                                    if (!inv.CanTransferItemTo(destInv, item.Type)) continue;
                                    if (inv.TransferItemTo(destInv, i, null, true, (VRage.MyFixedPoint)toMove)) {
                                        Log("Quota excess: " + GetDisplayName(item.Type) + " x" + FormatNumber(toMove) + " -> " + dest.CustomName);
                                        break;
                                    }
                                }
                            }
                            ops++;
                            if (ops % 10 == 0) yield return true;
                            continue; // handled
                        }
                    }
                }

                // --- Normal sorting ---
                string destTag = GetDestinationTag(item.Type);
                if (destTag == null) continue;

                // If this block IS a container for this tag, skip (item is home)
                if (isTaggedContainer && taggedContainers.ContainsKey(destTag) &&
                    taggedContainers[destTag].Contains(block)) continue;

                // Determine transfer limit for custom tags with quotas
                double moveLimit = -1; // -1 = unlimited
                string rawDestTag = destTag.Length > 2 ? destTag.Substring(1, destTag.Length - 2) : "";
                Dictionary<MyItemType, double> tagItemQuotas;
                if (customTags.TryGetValue(rawDestTag, out tagItemQuotas)) {
                    double tagQuota;
                    if (tagItemQuotas.TryGetValue(item.Type, out tagQuota) && tagQuota >= 0) {
                        double current = GetCustomTagFillAmount(rawDestTag, item.Type);
                        moveLimit = tagQuota - current;
                        if (moveLimit <= 0) continue; // quota already met
                    }
                }

                // Try to move to a tagged container
                bool moved = false;
                if (taggedContainers.ContainsKey(destTag)) {
                    foreach (var dest in taggedContainers[destTag]) {
                        if (dest == block) continue;
                        var destInv = dest.GetInventory(0);
                        if (!destInv.CanItemsBeAdded(1, item.Type)) continue;
                        if (!inv.CanTransferItemTo(destInv, item.Type)) continue;

                        if (moveLimit >= 0) {
                            double toMove = Math.Min(moveLimit, (double)item.Amount);
                            if (toMove <= 0) break; // quota filled
                            if (inv.TransferItemTo(destInv, i, null, true, (VRage.MyFixedPoint)toMove)) {
                                Log("Sorted " + GetDisplayName(item.Type) + " x" + FormatNumber(toMove) + " -> " + dest.CustomName);
                                moved = true;
                                break;
                            }
                        } else {
                            if (inv.TransferItemTo(destInv, i, null, true)) {
                                Log("Sorted " + item.Type.SubtypeId + " -> " + dest.CustomName);
                                moved = true;
                                break;
                            }
                        }
                    }
                }

                // Overflow fallback
                if (!moved) {
                    foreach (var dest in overflowContainers) {
                        if (dest == block) continue;
                        var destInv = dest.GetInventory(0);
                        if (!inv.CanTransferItemTo(destInv, item.Type)) continue;
                        if (!destInv.CanItemsBeAdded(1, item.Type)) continue;

                        if (inv.TransferItemTo(destInv, i, null, true)) {
                            Log("Overflow " + item.Type.SubtypeId + " -> " + dest.CustomName);
                            break;
                        }
                    }
                }

                ops++;
                if (ops % 10 == 0) yield return true;
            }
        }
    }
}

string GetDestinationTag(MyItemType itemType) {
    // Check custom tags first — highest priority wins
    string bestTag = null;
    int bestPri = -1;
    foreach (var kv in customTags) {
        double quota;
        if (kv.Value.TryGetValue(itemType, out quota)) {
            // If quota-limited, skip when quota is already met
            if (quota >= 0) {
                double current = GetCustomTagFillAmount(kv.Key, itemType);
                if (current >= quota) continue;
            }
            int pri = 0;
            customTagPriorities.TryGetValue(kv.Key, out pri);
            if (bestTag == null || pri > bestPri) {
                bestTag = "[" + kv.Key + "]";
                bestPri = pri;
            }
        }
    }
    if (bestTag != null) return bestTag;

    // Built-in category
    string typeId = itemType.TypeId;
    string tag;
    if (BUILTIN_CATEGORIES.TryGetValue(typeId, out tag)) return tag;

    return null;
}

// Count total amount of an item across all containers in a custom tag
double GetCustomTagFillAmount(string tagName, MyItemType itemType) {
    string bracket = "[" + tagName + "]";
    if (!taggedContainers.ContainsKey(bracket)) return 0;
    double total = 0;
    foreach (var block in taggedContainers[bracket]) {
        total += GetItemAmount(itemType, block);
    }
    return total;
}

// Find which custom tag (if any) claims this item type in a block
string GetItemOwnerCustomTag(IMyTerminalBlock block, MyItemType itemType) {
    string bestTag = null;
    int bestPri = -1;
    foreach (var kv in customTags) {
        if (!kv.Value.ContainsKey(itemType)) continue;
        string bracket = "[" + kv.Key + "]";
        if (!taggedContainers.ContainsKey(bracket)) continue;
        if (!taggedContainers[bracket].Contains(block)) continue;
        int pri = 0;
        customTagPriorities.TryGetValue(kv.Key, out pri);
        if (bestTag == null || pri > bestPri) {
            bestTag = kv.Key;
            bestPri = pri;
        }
    }
    return bestTag;
}

// ======================== MACHINE MANAGEMENT =================================

void ManageReactors() {
    MyItemType uraniumType = MyItemType.Parse(OB + T_INGOT + "/Uranium");

    foreach (var reactor in reactors) {
        if (!reactor.IsFunctional) continue;
        // Skip disabled reactors only if power management isn't controlling them
        if (!enablePowerManagement && !reactor.Enabled) continue;
        reactor.UseConveyorSystem = false;

        double target = reactor.CubeGrid.GridSize < 1f ? uraniumPerSmallReactor : uraniumPerLargeReactor;
        double current = GetItemAmount(uraniumType, reactor);

        if (current < target - 0.05) {
            double needed = target - current;
            var source = FindItemSource(uraniumType);
            if (source != null)
                TransferItems(uraniumType, source, 0, reactor, 0, needed);
        } else if (current > target + 0.05) {
            double excess = current - target;
            var dest = FindEmptyContainer(TAG_INGOT);
            if (dest != null)
                TransferItems(uraniumType, reactor, 0, dest, 0, excess);
        }
    }
}

void ManageGenerators() {
    MyItemType iceType = MyItemType.Parse(OB + T_ORE + "/Ice");

    foreach (var gen in generators) {
        if (!gen.IsFunctional || !gen.Enabled) continue;
        gen.UseConveyorSystem = false;

        double target = gen.CubeGrid.GridSize < 1f ? icePerSmallGenerator : icePerLargeGenerator;
        double current = GetItemAmount(iceType, gen);

        if (current < target * 0.8) {
            double needed = target - current;
            var source = FindItemSource(iceType);
            if (source != null)
                TransferItems(iceType, source, 0, gen, 0, needed);
        }
    }
}

void ManageBottles() {
    MyItemType o2Bottle = new MyItemType(OB + T_OXYB, "OxygenBottle");
    MyItemType h2Bottle = new MyItemType(OB + T_GASB, "HydrogenBottle");

    // Time-based rotation: every N minutes, pull all bottles out and insert fresh ones.
    // PB API can't read bottle gas level, so we rotate on a timer instead.
    bool doSwap = (DateTime.UtcNow - lastBottleSwap).TotalMinutes >= bottleSwapMinutes;

    foreach (var gen in generators) {
        if (!gen.IsFunctional) continue;
        var inv = gen.GetInventory(0);
        var items = new List<MyInventoryItem>();
        inv.GetItems(items);

        int o2Count = 0, h2Count = 0;

        // Pull bottles out on swap cycle, or pull extras anytime
        for (int i = items.Count - 1; i >= 0; i--) {
            var item = items[i];
            bool isO2 = (MyItemType)item.Type == o2Bottle;
            bool isH2 = (MyItemType)item.Type == h2Bottle;
            if (!isO2 && !isH2) continue;

            if (isO2) o2Count++;
            if (isH2) h2Count++;

            bool isExtra = (isO2 && o2Count > 1) || (isH2 && h2Count > 1);

            if (doSwap || isExtra) {
                var dest = FindEmptyContainer(TAG_BOTTLE);
                if (dest != null) {
                    inv.TransferItemTo(dest.GetInventory(0), i, null, true);
                    if (doSwap) Log("Bottle: rotated " + (isO2 ? "O2" : "H2") + " -> " + dest.CustomName);
                    if (isO2) o2Count--;
                    if (isH2) h2Count--;
                }
            }
        }

        // Insert a bottle if generator needs one
        if (o2Count == 0) {
            if (FindAndInsertBottle(o2Bottle, inv))
                Log("Bottle: O2 -> " + gen.CustomName);
        }
        if (h2Count == 0) {
            if (FindAndInsertBottle(h2Bottle, inv))
                Log("Bottle: H2 -> " + gen.CustomName);
        }
    }

    if (doSwap) lastBottleSwap = DateTime.UtcNow;
}

IEnumerator<bool> ManageRefineries() {
    if (refineries.Count == 0) yield break;

    // Clean up refinery output inventories -> move to ingot containers
    foreach (var refinery in refineries) {
        if (!refinery.IsWorking) continue;
        refinery.UseConveyorSystem = true;

        var outInv = refinery.GetInventory(1);
        var items = new List<MyInventoryItem>();
        outInv.GetItems(items);

        for (int i = items.Count - 1; i >= 0; i--) {
            var destTag = GetDestinationTag(items[i].Type);
            if (destTag != null && taggedContainers.ContainsKey(destTag)) {
                foreach (var dest in taggedContainers[destTag]) {
                    var destInv = dest.GetInventory(0);
                    if (outInv.TransferItemTo(destInv, i, null, true)) break;
                }
            }
            yield return true;
        }
    }
}

// ======================== ORE CYCLING ========================================

double ParseSmeltAmount(string str) {
    str = str.Trim().ToUpper();
    double mult = 1;
    if (str.EndsWith("G")) { mult = 1000000000; str = str.Substring(0, str.Length - 1); }
    else if (str.EndsWith("M")) { mult = 1000000; str = str.Substring(0, str.Length - 1); }
    else if (str.EndsWith("K")) { mult = 1000; str = str.Substring(0, str.Length - 1); }
    double val;
    if (!double.TryParse(str.Trim(), out val)) return -1;
    return val * mult;
}

void ReadSmeltTargets() {
    ingotTargets.Clear();

    foreach (var panel in allPanels) {
        string smeltFilter = GetLcdFilter(panel.CustomName, "[INV:Smelt");
        if (smeltFilter == null) continue;

        string data = panel.CustomData;
        if (string.IsNullOrWhiteSpace(data)) {
            InitSmeltPanel(panel);
            continue;
        }

        var lines = data.Split('\n');
        foreach (var rawLine in lines) {
            string line = rawLine.Trim();
            if (line.StartsWith("#") || !line.Contains("=")) continue;

            var parts = line.Split(new char[]{'='}, 2);
            if (parts.Length != 2) continue;

            string ingotName = parts[0].Trim();
            double target = ParseSmeltAmount(parts[1]);
            if (target <= 0) continue;

            // Match by SubtypeId or display name
            MyItemType ingotType = new MyItemType(OB + T_INGOT, ingotName);
            if (itemDb.ContainsKey(ingotType) || globalCounts.ContainsKey(ingotType)) {
                ingotTargets[ingotType] = target;
            } else {
                foreach (var kv in itemDb) {
                    if (!kv.Key.TypeId.Contains(T_INGOT)) continue;
                    if (kv.Value.displayName == ingotName || kv.Key.SubtypeId == ingotName) {
                        ingotTargets[kv.Key] = target;
                        break;
                    }
                }
            }
        }
    }
}

void InitSmeltPanel(IMyTextPanel panel) {
    var sb = new System.Text.StringBuilder();
    sb.AppendLine("# === Ore Smelting Targets ===");
    sb.AppendLine("# Set target amounts for each ingot type.");
    sb.AppendLine("# The script will prioritize smelting ore for");
    sb.AppendLine("# ingots that are below their target.");
    sb.AppendLine("# When all targets are met, refineries cycle");
    sb.AppendLine("# through all available ores evenly.");
    sb.AppendLine("#");
    sb.AppendLine("# Supports K/M/G suffixes:");
    sb.AppendLine("#   Iron=100M    (100,000,000)");
    sb.AppendLine("#   Silicon=10M  (10,000,000)");
    sb.AppendLine("#   Gold=500K    (500,000)");
    sb.AppendLine("#   Uranium=1000 (1,000)");
    sb.AppendLine("# Set to 0 to skip targeting that ingot.");
    sb.AppendLine("");
    sb.AppendLine("Iron=0");
    sb.AppendLine("Nickel=0");
    sb.AppendLine("Cobalt=0");
    sb.AppendLine("Silicon=0");
    sb.AppendLine("Silver=0");
    sb.AppendLine("Gold=0");
    sb.AppendLine("Platinum=0");
    sb.AppendLine("Uranium=0");
    sb.AppendLine("Magnesium=0");
    sb.AppendLine("Stone=0");
    panel.CustomData = sb.ToString();
    panel.Font = defaultFont;
    panel.FontSize = defaultFontSize;
    panel.TextPadding = defaultPadding;
    panel.ContentType = ContentType.TEXT_AND_IMAGE;
}

IEnumerator<bool> ManageOreCycling() {
    if (refineries.Count == 0) yield break;

    // Build list of all available ores (exclude Ice — processed by generators)
    string[] oreNames = { "Iron", "Nickel", "Cobalt", "Silicon", "Silver",
                          "Gold", "Platinum", "Uranium", "Magnesium", "Stone", "Scrap" };
    var allOres = new List<MyItemType>();
    foreach (var name in oreNames) {
        MyItemType oreType = new MyItemType(OB + T_ORE, name);
        if (GetGlobalCount(oreType) > 0) allOres.Add(oreType);
    }

    // Build priority list: ores for below-target ingots
    var neededOres = new List<KeyValuePair<MyItemType, double>>();
    var neededSet = new HashSet<string>();

    foreach (var kv in ingotTargets) {
        double current = GetGlobalCount(kv.Key);
        if (current >= kv.Value) continue;

        string oreSubtype = kv.Key.SubtypeId;
        MyItemType oreType = new MyItemType(OB + T_ORE, oreSubtype);
        if (GetGlobalCount(oreType) <= 0) continue;

        double urgency = (kv.Value - current) / kv.Value;
        neededOres.Add(new KeyValuePair<MyItemType, double>(oreType, urgency));
        neededSet.Add(oreSubtype);
    }

    // Sort by urgency (most needed first)
    neededOres.Sort((a, b) => b.Value.CompareTo(a.Value));

    bool priorityMode = neededOres.Count > 0;
    int assignIdx = 0;

    foreach (var refinery in refineries) {
        if (!refinery.IsWorking) continue;
        if (refinery.CustomName.Contains(TAG_MANUAL)) continue;

        var inputInv = refinery.GetInventory(0);
        var items = new List<MyInventoryItem>();
        inputInv.GetItems(items);

        // Identify what ore is currently in the refinery
        string currentOreSub = null;
        double currentAmount = 0;
        foreach (var item in items) {
            if (!item.Type.TypeId.Contains(T_ORE)) continue;
            if (currentOreSub == null) currentOreSub = item.Type.SubtypeId;
            if (item.Type.SubtypeId == currentOreSub)
                currentAmount += (double)item.Amount;
        }

        if (priorityMode) {
            // === PRIORITY MODE: focus on below-target ingots ===
            MyItemType assignedOre = neededOres[assignIdx % neededOres.Count].Key;
            assignIdx++;

            if (currentOreSub == assignedOre.SubtypeId) {
                // Already processing assigned ore — top up if low
                if (currentAmount < orePerRefinery * 0.5)
                    FillRefineryOre(refinery, assignedOre, orePerRefinery - currentAmount);
            } else if (currentOreSub != null && neededSet.Contains(currentOreSub)) {
                // Processing a different but still-needed ore — leave it, just top up
                MyItemType curOre = new MyItemType(OB + T_ORE, currentOreSub);
                if (currentAmount < orePerRefinery * 0.5)
                    FillRefineryOre(refinery, curOre, orePerRefinery - currentAmount);
            } else {
                // Processing unneeded ore or empty — swap to assigned ore
                if (currentOreSub != null) {
                    for (int i = items.Count - 1; i >= 0; i--) {
                        if (!items[i].Type.TypeId.Contains(T_ORE)) continue;
                        var dest = FindEmptyContainer(TAG_ORE);
                        if (dest != null)
                            inputInv.TransferItemTo(dest.GetInventory(0), i, null, true);
                    }
                    Log("Ore: pulled " + currentOreSub + " from " + refinery.CustomName);
                }
                FillRefineryOre(refinery, assignedOre, orePerRefinery);
                Log("Ore: " + assignedOre.SubtypeId + " -> " + refinery.CustomName);
            }
        } else if (allOres.Count > 0) {
            // === CYCLING MODE: spread all ores across refineries ===
            // Only intervene when refinery is empty or very low
            if (currentOreSub == null || currentAmount < 100) {
                MyItemType nextOre = allOres[oreRotationIndex % allOres.Count];
                oreRotationIndex = (oreRotationIndex + 1) % allOres.Count;
                FillRefineryOre(refinery, nextOre, orePerRefinery);
                Log("Ore: cycled " + nextOre.SubtypeId + " -> " + refinery.CustomName);
            }
        }

        yield return true;
    }
}

void FillRefineryOre(IMyRefinery refinery, MyItemType oreType, double amount) {
    // Pull ore from [Ore] tagged containers first
    if (taggedContainers.ContainsKey(TAG_ORE)) {
        foreach (var block in taggedContainers[TAG_ORE]) {
            double available = GetItemAmount(oreType, block);
            if (available <= 0) continue;
            double toMove = Math.Min(available, amount);
            TransferItems(oreType, block, 0, refinery, 0, toMove);
            amount -= toMove;
            if (amount <= 0) return;
        }
    }
    // Fallback: search all containers
    if (amount > 0) {
        var source = FindItemSource(oreType, refinery);
        if (source != null)
            TransferItems(oreType, source, 0, refinery, 0, amount);
    }
}

// ======================== AUTO-CRAFTING ======================================

void ReadCraftTargets() {
    craftTargets.Clear();

    foreach (var panel in allPanels) {
        string craftFilter = GetLcdFilter(panel.CustomName, "[INV:Craft");
        if (craftFilter == null) continue;

        string data = panel.CustomData;
        if (string.IsNullOrWhiteSpace(data)) {
            // Only auto-generate config on [INV:Craft] or [INV:Craft:Targets]
            string cf = craftFilter.ToLower();
            if (cf == "" || cf == "targets") InitCraftPanel(panel);
            continue;
        }

        var lines = data.Split('\n');
        foreach (var rawLine in lines) {
            string line = rawLine.Trim();
            if (line.StartsWith("#") || line.StartsWith("~") || !line.Contains("=")) continue;

            var eqParts = line.Split(new char[]{'='}, 2);
            if (eqParts.Length != 2) continue;

            string itemSpec = eqParts[0].Trim();
            double target;
            if (!double.TryParse(eqParts[1].Trim(), out target)) continue;
            if (target <= 0) continue;

            // Parse SubtypeId:DisplayName format (or plain name for legacy)
            string lookupId = itemSpec;
            string customName = null;
            int colonIdx = itemSpec.IndexOf(':');
            if (colonIdx > 0) {
                lookupId = itemSpec.Substring(0, colonIdx).Trim();
                customName = itemSpec.Substring(colonIdx + 1).Trim();
            }

            // Find matching item in database by SubtypeId or displayName
            bool found = false;
            foreach (var kv in itemDb) {
                if (kv.Key.SubtypeId == lookupId || kv.Value.displayName == lookupId || kv.Value.displayName == itemSpec) {
                    craftTargets[kv.Key] = target;
                    if (!string.IsNullOrEmpty(customName) && customName != kv.Value.displayName)
                        customNames[kv.Key.SubtypeId] = customName;
                    found = true;
                    break;
                }
            }

            // Modded / undiscovered item support
            if (!found) {
                if (lookupId.Contains("/")) {
                    var typeParts = lookupId.Split('/');
                    if (typeParts.Length == 2) {
                        var itemType = new MyItemType(typeParts[0], typeParts[1]);
                        craftTargets[itemType] = target;
                        if (!string.IsNullOrEmpty(customName))
                            customNames[typeParts[1]] = customName;
                    }
                } else {
                    string[] tryTypes = { OB+T_COMP, OB+T_AMMO, OB+T_GUN, OB+T_FOOD, OB+T_OXYB, OB+T_GASB, OB+T_PHYS };
                    bool matched = false;
                    foreach (var tid in tryTypes) {
                        var candidate = new MyItemType(tid, lookupId);
                        if (globalCounts.ContainsKey(candidate)) {
                            craftTargets[candidate] = target;
                            matched = true;
                            break;
                        }
                    }
                    if (!matched)
                        craftTargets[new MyItemType(OB + T_COMP, lookupId)] = target;
                }
            }
        }
    }
}

void InitCraftPanel(IMyTextPanel panel) {
    var sb = new System.Text.StringBuilder();
    sb.AppendLine("# === Auto-Crafting Targets ===");
    sb.AppendLine("# Edit the number after = to set a target.");
    sb.AppendLine("# The screen shows your progress.");
    sb.AppendLine("# To RENAME an item, change the name after the colon:");
    sb.AppendLine("#   SteelPlate:My Steel=5000");
    sb.AppendLine("");

    // Auto-generate from itemDb grouped by category
    var cats = new SortedDictionary<string, List<KeyValuePair<MyItemType, ItemInfo>>>();
    foreach (var kv in itemDb) {
        if (!IsCraftable(kv.Key)) continue;
        string cat = kv.Value.category;
        if (!cats.ContainsKey(cat))
            cats[cat] = new List<KeyValuePair<MyItemType, ItemInfo>>();
        cats[cat].Add(kv);
    }
    foreach (var catKv in cats) {
        sb.AppendLine("# --- " + catKv.Key + " ---");
        catKv.Value.Sort((a, b) => a.Value.displayName.CompareTo(b.Value.displayName));
        foreach (var kv in catKv.Value) {
            sb.AppendLine(kv.Key.SubtypeId + ":" + kv.Value.displayName + "=0");
        }
        sb.AppendLine("");
    }
    sb.AppendLine("# --- Modded Items ---");
    sb.AppendLine("# Add modded: SubtypeId:Display Name=Target");
    panel.CustomData = sb.ToString();
    panel.Font = defaultFont;
    panel.FontSize = defaultFontSize;
    panel.TextPadding = defaultPadding;
    panel.ContentType = ContentType.TEXT_AND_IMAGE;
}

bool IsCraftable(MyItemType type) {
    string tid = type.TypeId;
    return tid.Contains(T_COMP) || tid.Contains(T_AMMO) || tid.Contains(T_GUN) ||
           tid.Contains(T_OXYB) || tid.Contains(T_GASB) || tid.Contains(T_FOOD);
}

IEnumerator<bool> RunAutoCrafting() {
    if (assemblers.Count == 0 || craftTargets.Count == 0) yield break;

    // Prepare assemblers: enable conveyor pulling, no repeat
    var usableAssemblers = new List<IMyAssembler>();
    foreach (var asm in assemblers) {
        if (asm.CustomName.Contains(TAG_MANUAL)) continue;
        if (!asm.IsWorking) continue;
        asm.CooperativeMode = false;
        asm.Repeating = false;
        asm.UseConveyorSystem = true;
        if (asm.Mode == MyAssemblerMode.Assembly)
            usableAssemblers.Add(asm);
    }
    if (usableAssemblers.Count == 0) yield break;

    // Pre-scan assembler queues so we don't re-queue items already pending
    var queuedAmounts = new Dictionary<string, int>();
    foreach (var asm in usableAssemblers) {
        var queue = new List<MyProductionItem>();
        asm.GetQueue(queue);
        foreach (var qi in queue) {
            string bpKey = qi.BlueprintId.ToString();
            int amt = (int)qi.Amount;
            if (queuedAmounts.ContainsKey(bpKey))
                queuedAmounts[bpKey] += amt;
            else
                queuedAmounts[bpKey] = amt;
        }
    }

    // Build craft orders
    var orders = new List<CraftOrder>();
    foreach (var kv in craftTargets) {
        double current = GetGlobalCount(kv.Key);
        double target = kv.Value;
        double deficit = target - current;

        if (deficit <= 0) continue;

        MyDefinitionId bpId;
        if (!TryGetBlueprint(kv.Key, out bpId)) {
            Warn("No blueprint for " + GetDisplayName(kv.Key) + " — use [Learn] assembler");
            continue;
        }

        // Subtract items already queued in assemblers
        int queued;
        if (queuedAmounts.TryGetValue(bpId.ToString(), out queued))
            deficit -= queued;
        if (deficit <= 0) continue;

        orders.Add(new CraftOrder {
            blueprint = bpId,
            amount = (int)Math.Ceiling(deficit),
            itemType = kv.Key,
            priority = deficit / target
        });
    }

    // Sort by priority (most needed first)
    orders.Sort((a, b) => b.priority.CompareTo(a.priority));

    // Distribute across assemblers
    foreach (var order in orders) {
        int perAssembler = Math.Max(1, (int)Math.Ceiling((double)order.amount / usableAssemblers.Count));
        int remaining = order.amount;

        foreach (var asm in usableAssemblers) {
            if (remaining <= 0) break;
            if (!asm.CanUseBlueprint(order.blueprint)) continue;

            int qty = Math.Min(perAssembler, remaining);
            asm.AddQueueItem(order.blueprint, (MyFixedPoint)qty);
            remaining -= qty;
        }

        if (remaining > 0)
            Warn(GetDisplayName(order.itemType) + ": no assembler accepts this blueprint");

        yield return true;
    }
}

bool TryGetBlueprint(MyItemType itemType, out MyDefinitionId blueprintId) {
    blueprintId = default(MyDefinitionId);

    // Check our map
    if (blueprintMap.ContainsKey(itemType.SubtypeId)) {
        blueprintId = blueprintMap[itemType.SubtypeId];
        // Verify at least one assembler can use it
        foreach (var asm in assemblers) {
            if (asm.CanUseBlueprint(blueprintId)) return true;
        }
    }

    // Try to guess blueprint name
    string[] suffixes = { "", "Component", "Magazine" };
    string[] prefixes = { "", "Position0010_", "Position0020_", "Position0030_" };

    foreach (var prefix in prefixes) {
        foreach (var suffix in suffixes) {
            string bpName = BP_PREFIX + prefix + itemType.SubtypeId + suffix;
            MyDefinitionId candidate;
            if (!MyDefinitionId.TryParse(bpName, out candidate)) continue;

            foreach (var asm in assemblers) {
                if (asm.CanUseBlueprint(candidate)) {
                    blueprintId = candidate;
                    blueprintMap[itemType.SubtypeId] = candidate;
                    Log("Learned blueprint: " + itemType.SubtypeId);
                    return true;
                }
            }
        }
    }

    return false;
}

// ======================== ASSEMBLER LEARNING =================================

void LearnFromAssemblers() {
    foreach (var asm in learningAssemblers) {
        if (!asm.IsWorking) continue;
        long asmId = asm.EntityId;

        // Get current production queue
        var queue = new List<MyProductionItem>();
        asm.GetQueue(queue);

        // Track the active blueprint — update when queue has items,
        // fall back to last known when queue empties (item just finished)
        MyDefinitionId currentBp = default(MyDefinitionId);
        if (queue.Count > 0) {
            currentBp = queue[0].BlueprintId;
            lastLearnBp[asmId] = currentBp;
        } else if (lastLearnBp.ContainsKey(asmId)) {
            currentBp = lastLearnBp[asmId];
        } else {
            continue; // No queue and no history — nothing to learn from
        }

        // Check output inventory for items we haven't mapped yet
        var outInv = asm.GetInventory(1);
        var items = new List<MyInventoryItem>();
        outInv.GetItems(items);

        foreach (var item in items) {
            string sub = item.Type.SubtypeId;
            if (blueprintMap.ContainsKey(sub)) continue;

            // New item! Map it to the current blueprint
            blueprintMap[sub] = currentBp;
            Log("Learned: " + sub + " <- " + currentBp.SubtypeName);

            // Register in item database
            if (!itemDb.ContainsKey(item.Type)) {
                itemDb[item.Type] = new ItemInfo(item.Type);
            }

            // Add to craft panel modded section
            AddLearnedToCraftPanel(sub);
        }
    }
}

void AddLearnedToCraftPanel(string subtypeId) {
    string displayName = subtypeId;
    foreach (var kv in itemDb) {
        if (kv.Key.SubtypeId == subtypeId) { displayName = kv.Value.displayName; break; }
    }
    foreach (var panel in allPanels) {
        if (GetLcdFilter(panel.CustomName, "[INV:Craft") == null) continue;
        string data = panel.CustomData;
        if (string.IsNullOrWhiteSpace(data)) continue;
        if (data.Contains(subtypeId + ":") || data.Contains(subtypeId + "=")) continue;
        panel.CustomData = data.TrimEnd() + "\n" + subtypeId + ":" + displayName + "=0";
    }
}

// ======================== LOADOUT SYSTEM =====================================

void ReadLoadoutProfiles() {
    loadoutProfiles.Clear();

    foreach (var panel in allPanels) {
        string name = panel.CustomName;
        if (!name.Contains(LCD_LOADOUT)) continue;

        // Extract profile name: [INV:Loadout:ProfileName]
        int start = name.IndexOf(LCD_LOADOUT) + LCD_LOADOUT.Length;
        int end = name.IndexOf(']', start);
        if (end < 0) continue;
        string profileName = name.Substring(start, end - start);

        string data = panel.CustomData;
        if (string.IsNullOrWhiteSpace(data)) {
            InitLoadoutPanel(panel, profileName);
            continue;
        }

        var profile = new Dictionary<string, Dictionary<MyItemType, double>>();
        string currentSection = null;

        var lines = data.Split('\n');
        foreach (var rawLine in lines) {
            string line = rawLine.Trim();
            if (line.StartsWith("[") && line.EndsWith("]")) {
                currentSection = line.Substring(1, line.Length - 2);
                if (!profile.ContainsKey(currentSection))
                    profile[currentSection] = new Dictionary<MyItemType, double>();
                continue;
            }

            if (currentSection == null || !line.Contains("=")) continue;
            var parts = line.Split('=');
            if (parts.Length != 2) continue;

            string itemName = parts[0].Trim();
            double amount;
            if (!double.TryParse(parts[1].Trim(), out amount)) continue;

            // Resolve item name to MyItemType
            foreach (var kv in itemDb) {
                if (kv.Value.displayName == itemName || kv.Key.SubtypeId == itemName) {
                    profile[currentSection][kv.Key] = amount;
                    break;
                }
            }
        }

        loadoutProfiles[profileName] = profile;
    }
}

void InitLoadoutPanel(IMyTextPanel panel, string profileName) {
    var sb = new System.Text.StringBuilder();
    sb.AppendLine("# Loadout Profile: " + profileName);
    sb.AppendLine("# Sections define which block types on the docked ship to fill.");
    sb.AppendLine("# Assign this profile by adding [Loadout:" + profileName + "] to a connector.");
    sb.AppendLine("");
    sb.AppendLine("[Reactors]");
    sb.AppendLine("Uranium=100");
    sb.AppendLine("");
    sb.AppendLine("[O2Generators]");
    sb.AppendLine("Ice=500");
    sb.AppendLine("");
    sb.AppendLine("[Turrets]");
    sb.AppendLine("# Add ammo types here");
    sb.AppendLine("");
    sb.AppendLine("[Cargo]");
    sb.AppendLine("# Add items to stock in cargo");
    panel.CustomData = sb.ToString();
}

IEnumerator<bool> ProcessLoadouts() {
    foreach (var conn in connectors) {
        string name = conn.CustomName;
        if (!name.Contains("[Loadout:")) continue;
        if (conn.Status != MyShipConnectorStatus.Connected) continue;
        if (conn.OtherConnector == null) continue;

        // Extract profile name
        int start = name.IndexOf("[Loadout:") + 9;
        int end = name.IndexOf(']', start);
        if (end < 0) continue;
        string profileName = name.Substring(start, end - start);

        Dictionary<string, Dictionary<MyItemType, double>> profile;
        if (!loadoutProfiles.TryGetValue(profileName, out profile)) continue;

        // Get blocks on the connected grid
        var otherGrid = conn.OtherConnector.CubeGrid;
        var otherBlocks = new List<IMyTerminalBlock>();
        GridTerminalSystem.GetBlocksOfType<IMyTerminalBlock>(otherBlocks,
            b => b.HasInventory && b.CubeGrid == otherGrid);

        foreach (var sectionKv in profile) {
            string sectionName = sectionKv.Key.ToLower();

            foreach (var itemKv in sectionKv.Value) {
                foreach (var destBlock in otherBlocks) {
                    bool match = false;
                    if (sectionName == "reactors" && destBlock is IMyReactor) match = true;
                    else if (sectionName == "o2generators" && destBlock is IMyGasGenerator) match = true;
                    else if (sectionName == "turrets" && destBlock is IMyUserControllableGun) match = true;
                    else if (sectionName == "cargo" && destBlock is IMyCargoContainer) match = true;

                    if (!match) continue;

                    double current = GetItemAmount(itemKv.Key, destBlock);
                    double needed = itemKv.Value - current;
                    if (needed <= 0) continue;

                    var source = FindItemSource(itemKv.Key);
                    if (source != null) {
                        TransferItems(itemKv.Key, source, 0, destBlock, 0, needed);
                        Log("Loadout: " + needed + "x " + itemKv.Key.SubtypeId + " -> " + destBlock.CustomName);
                    }
                }
                yield return true;
            }
        }
    }
}

// ======================== POWER MANAGEMENT ===================================

void ReadPowerConfig() {
    foreach (var panel in allPanels) {
        if (!panel.CustomName.Contains(LCD_POWER)) continue;

        string data = panel.CustomData;
        if (string.IsNullOrWhiteSpace(data) || !data.Contains("=")) {
            InitPowerPanel(panel);
            continue;
        }

        var lines = data.Split('\n');
        foreach (var rawLine in lines) {
            string line = rawLine.Trim();
            if (line.StartsWith("#") || !line.Contains("=")) continue;
            var parts = line.Split('=');
            if (parts.Length != 2) continue;

            string key = parts[0].Trim();
            string val = parts[1].Trim();

            if (key == "UpperThreshold") double.TryParse(val, out powerUpperThreshold);
            else if (key == "LowerThreshold") double.TryParse(val, out powerLowerThreshold);
            else if (key == "ManageReactors") managePowerReactors = val.ToLower() == "true";
            else if (key == "ManageHydroEngines") managePowerHydroEngines = val.ToLower() == "true";
            else if (key == "GasUpperThreshold") double.TryParse(val, out gasUpperThreshold);
            else if (key == "GasLowerThreshold") double.TryParse(val, out gasLowerThreshold);
            else if (key == "ManageGasGenerators") manageGasGenerators = val.ToLower() == "true";
        }
    }
}

void InitPowerPanel(IMyTextPanel panel) {
    var sb = new System.Text.StringBuilder();
    sb.AppendLine("# Power & Gas Management Configuration");
    sb.AppendLine("# Battery charge thresholds for hysteresis power cycling.");
    sb.AppendLine("# When batteries >= UpperThreshold: reactors OFF, batteries DISCHARGE");
    sb.AppendLine("# When batteries <= LowerThreshold: reactors ON, batteries AUTO");
    sb.AppendLine("");
    sb.AppendLine("UpperThreshold=95");
    sb.AppendLine("LowerThreshold=80");
    sb.AppendLine("ManageReactors=true");
    sb.AppendLine("ManageHydroEngines=true");
    sb.AppendLine("");
    sb.AppendLine("# Gas management: turn O2 generators OFF when H2 tanks >= GasUpperThreshold");
    sb.AppendLine("# Turn them back ON when H2 tanks <= GasLowerThreshold");
    sb.AppendLine("GasUpperThreshold=95");
    sb.AppendLine("GasLowerThreshold=80");
    sb.AppendLine("ManageGasGenerators=true");
    panel.CustomData = sb.ToString();
    panel.Font = defaultFont;
    panel.FontSize = defaultFontSize;
    panel.TextPadding = defaultPadding;
    panel.ContentType = ContentType.TEXT_AND_IMAGE;
}

void ManagePower() {
    if (batteries.Count == 0) return;

    // Calculate total battery charge %
    float totalStored = 0, totalMax = 0;
    foreach (var bat in batteries) {
        totalStored += bat.CurrentStoredPower;
        totalMax += bat.MaxStoredPower;
    }
    double chargePercent = totalMax > 0 ? (totalStored / totalMax) * 100 : 0;

    // Hysteresis state machine
    if (!powerDischargeMode && chargePercent >= powerUpperThreshold) {
        powerDischargeMode = true;
        Log("Power: " + chargePercent.ToString("0.0") + "% >= " + powerUpperThreshold + "%, DISCHARGE mode");
    } else if (powerDischargeMode && chargePercent <= powerLowerThreshold) {
        powerDischargeMode = false;
        Log("Power: " + chargePercent.ToString("0.0") + "% <= " + powerLowerThreshold + "%, NORMAL mode");
    }

    // Apply current state
    if (powerDischargeMode) {
        // Discharge: reactors OFF, H2 engines OFF, batteries DISCHARGE
        if (managePowerReactors) {
            foreach (var reactor in reactors) reactor.Enabled = false;
        }
        if (managePowerHydroEngines) {
            foreach (var engine in hydrogenEngines)
                (engine as IMyFunctionalBlock).Enabled = false;
        }
        foreach (var bat in batteries) bat.ChargeMode = ChargeMode.Discharge;
    } else {
        // Normal: reactors ON, H2 engines ON, batteries AUTO
        if (managePowerReactors) {
            foreach (var reactor in reactors) reactor.Enabled = true;
        }
        if (managePowerHydroEngines) {
            foreach (var engine in hydrogenEngines)
                (engine as IMyFunctionalBlock).Enabled = true;
        }
        foreach (var bat in batteries) bat.ChargeMode = ChargeMode.Auto;
    }
}

void ManageGas() {
    if (gasTanks.Count == 0 || !manageGasGenerators) return;

    // Calculate average H2 fill percentage
    double h2Total = 0; int h2Count = 0;
    foreach (var tank in gasTanks) {
        if (tank.BlockDefinition.SubtypeId.Contains("Hydrogen")) {
            h2Total += tank.FilledRatio;
            h2Count++;
        }
    }
    if (h2Count == 0) return;
    double h2Percent = (h2Total / h2Count) * 100;

    // Hysteresis: generators OFF when H2 full, ON when H2 low
    if (!gasStockpileMode && h2Percent >= gasUpperThreshold) {
        gasStockpileMode = true;
        Log("Gas: H2 " + h2Percent.ToString("0.0") + "% >= " + gasUpperThreshold + "%, generators OFF");
    } else if (gasStockpileMode && h2Percent <= gasLowerThreshold) {
        gasStockpileMode = false;
        Log("Gas: H2 " + h2Percent.ToString("0.0") + "% <= " + gasLowerThreshold + "%, generators ON");
    }

    foreach (var gen in generators) {
        if (gen.CustomName.Contains(TAG_MANUAL)) continue;
        gen.Enabled = !gasStockpileMode;
    }
}

void UpdatePowerDisplay(IMyTextPanel panel) {
    panel.ContentType = ContentType.TEXT_AND_IMAGE;
    panel.Font = defaultFont;
    panel.FontSize = defaultFontSize;
    panel.TextPadding = defaultPadding;

    var sb = new System.Text.StringBuilder();
    sb.AppendLine("=== Power & Gas ===");
    sb.AppendLine("");

    // Battery charge totals
    float totalStored = 0, totalMax = 0;
    float totalInput = 0, totalOutput = 0;
    foreach (var bat in batteries) {
        totalStored += bat.CurrentStoredPower;
        totalMax += bat.MaxStoredPower;
        totalInput += bat.CurrentInput;
        totalOutput += bat.CurrentOutput;
    }
    double chargePercent = totalMax > 0 ? (totalStored / totalMax) * 100 : 0;
    double chargeRatio = totalMax > 0 ? totalStored / totalMax : 0;

    sb.AppendLine("Mode: " + (powerDischargeMode ? "DISCHARGE" : "NORMAL"));
    sb.AppendLine("Battery: " + chargePercent.ToString("0.0") + "% " + MakeBar(chargeRatio, 15));
    sb.AppendLine("  " + FormatPower(totalStored * 1000) + "h / " + FormatPower(totalMax * 1000) + "h");
    sb.AppendLine("  In: " + FormatPower(totalInput * 1000) + "  Out: " + FormatPower(totalOutput * 1000));
    sb.AppendLine("  Batteries: " + batteries.Count);
    sb.AppendLine("Thresholds: " + powerLowerThreshold + "% - " + powerUpperThreshold + "%");
    sb.AppendLine("");

    // Reactor status
    if (managePowerReactors && reactors.Count > 0) {
        int reactorsOn = 0;
        foreach (var r in reactors) { if (r.Enabled) reactorsOn++; }
        sb.AppendLine("Reactors: " + reactorsOn + "/" + reactors.Count + (reactorsOn > 0 ? " ON" : " OFF"));
    }

    // H2 Engine status
    if (managePowerHydroEngines && hydrogenEngines.Count > 0) {
        int enginesOn = 0;
        foreach (var e in hydrogenEngines) { if ((e as IMyFunctionalBlock).Enabled) enginesOn++; }
        sb.AppendLine("H2 Engines: " + enginesOn + "/" + hydrogenEngines.Count + (enginesOn > 0 ? " ON" : " OFF"));
    }

    // --- Gas Section ---
    if (gasTanks.Count > 0) {
        sb.AppendLine("");
        sb.AppendLine("--- Gas ---");
        double h2Total = 0; int h2Count = 0;
        double o2Total = 0; int o2Count = 0;
        foreach (var tank in gasTanks) {
            if (tank.BlockDefinition.SubtypeId.Contains("Hydrogen")) {
                h2Total += tank.FilledRatio; h2Count++;
            } else {
                o2Total += tank.FilledRatio; o2Count++;
            }
        }
        if (h2Count > 0) {
            double h2Pct = (h2Total / h2Count) * 100;
            sb.AppendLine("H2: " + h2Pct.ToString("0.0") + "% " + MakeBar(h2Total / h2Count, 12) + " (" + h2Count + " tanks)");
        }
        if (o2Count > 0) {
            double o2Pct = (o2Total / o2Count) * 100;
            sb.AppendLine("O2: " + o2Pct.ToString("0.0") + "% " + MakeBar(o2Total / o2Count, 12) + " (" + o2Count + " tanks)");
        }
        if (manageGasGenerators) {
            int gensOn = 0;
            foreach (var g in generators) { if (g.Enabled) gensOn++; }
            sb.AppendLine("O2 Gens: " + gensOn + "/" + generators.Count + (gasStockpileMode ? " OFF (full)" : " ON"));
            sb.AppendLine("Gas Thresholds: " + gasLowerThreshold + "% - " + gasUpperThreshold + "%");
        }
    }

    // --- Top 5 Power Consumers ---
    sb.AppendLine("");
    sb.AppendLine("--- Top Power Consumers ---");
    var funcBlocks = new List<IMyFunctionalBlock>();
    GridTerminalSystem.GetBlocksOfType(funcBlocks, b => b.IsSameConstructAs(Me) && b.Enabled);
    var consumers = new List<KeyValuePair<string, double>>();
    foreach (var fb in funcBlocks) {
        double draw = GetBlockPowerDraw(fb);
        if (draw > 0.001) {
            consumers.Add(new KeyValuePair<string, double>(fb.CustomName, draw));
        }
    }
    consumers.Sort((a, b) => b.Value.CompareTo(a.Value));
    int shown = Math.Min(5, consumers.Count);
    for (int i = 0; i < shown; i++) {
        string bName = consumers[i].Key;
        if (bName.Length > 22) bName = bName.Substring(0, 22);
        sb.AppendLine((i + 1) + ". " + bName.PadRight(22) + FormatPower(consumers[i].Value));
    }
    if (consumers.Count == 0) sb.AppendLine("  (no data)");

    panel.WriteText(sb.ToString());
}

// ======================== SHIP FUELING =======================================

IEnumerator<bool> FuelConnectedShips() {
    foreach (var conn in connectors) {
        if (!conn.CustomName.Contains(TAG_FUEL)) continue;
        long cid = conn.EntityId;

        // If not connected or unlocked, clear fueled state so we re-fuel next time
        if (conn.Status != MyShipConnectorStatus.Connected || conn.OtherConnector == null) {
            fueledConnectors.Remove(cid);
            continue;
        }

        // Already fueled this connection? Skip.
        if (fueledConnectors.Contains(cid)) continue;

        var otherGrid = conn.OtherConnector.CubeGrid;

        // Set connected ship's batteries to Recharge
        var otherBatteries = new List<IMyBatteryBlock>();
        GridTerminalSystem.GetBlocksOfType(otherBatteries, b => b.CubeGrid == otherGrid);
        foreach (var bat in otherBatteries) {
            if (bat.ChargeMode != ChargeMode.Recharge) {
                bat.ChargeMode = ChargeMode.Recharge;
            }
        }
        yield return true;

        // Set connected ship's gas tanks to Stockpile (fill from grid)
        var otherTanks = new List<IMyGasTank>();
        GridTerminalSystem.GetBlocksOfType(otherTanks, b => b.CubeGrid == otherGrid);
        foreach (var tank in otherTanks) {
            if (!tank.Stockpile) {
                tank.Stockpile = true;
            }
        }
        yield return true;

        // Mark as fueled — won't run again until disconnected and reconnected
        fueledConnectors.Add(cid);
        if (otherBatteries.Count > 0 || otherTanks.Count > 0) {
            Log("Fueling: " + otherBatteries.Count + " bats, " + otherTanks.Count + " tanks on " + conn.CustomName);
        }
    }
}

// ======================== DISPLAY SYSTEM =====================================

string GetLcdFilter(string name, string tagPrefix) {
    // Returns: null = tag not found, "" = show all, "filter" = named filter or page number
    int idx = name.IndexOf(tagPrefix);
    if (idx < 0) return null;
    int after = idx + tagPrefix.Length;
    if (after >= name.Length || name[after] == ']') return "";
    if (name[after] == ':') {
        int end = name.IndexOf(']', after);
        if (end > after)
            return name.Substring(after + 1, end - after - 1).Trim();
    }
    return "";
}

IEnumerator<bool> UpdateDisplays() {
    foreach (var panel in allPanels) {
        if (panel == null) continue;
        string name = panel.CustomName;

        // --- Status: [INV:Status], [INV:Status:Ores], [INV:Status:Ores Ingots] ---
        string statusFilter = GetLcdFilter(name, "[INV:Status");
        if (statusFilter != null) {
            UpdateStatusDisplay(panel, statusFilter);
            yield return true;
        }

        // --- Craft: [INV:Craft], [INV:Craft:Activity], [INV:Craft:Components] ---
        string craftFilter = GetLcdFilter(name, "[INV:Craft");
        if (craftFilter != null) {
            UpdateCraftDisplay(panel, craftFilter);
            yield return true;
        }

        // --- Power LCD ---
        if (name.Contains(LCD_POWER)) {
            UpdatePowerDisplay(panel);
            yield return true;
        }

        // --- Log LCD ---
        if (name.Contains(LCD_LOG)) {
            UpdateLogDisplay(panel);
            yield return true;
        }

        // --- Warnings LCD ---
        if (name.Contains(LCD_WARN)) {
            UpdateWarningsDisplay(panel);
            yield return true;
        }

        // --- Smelt LCD ---
        string smeltFilter = GetLcdFilter(name, "[INV:Smelt");
        if (smeltFilter != null) {
            UpdateSmeltDisplay(panel, smeltFilter);
            yield return true;
        }
    }
}

void UpdateStatusDisplay(IMyTextPanel panel, string filter = "") {
    panel.ContentType = ContentType.TEXT_AND_IMAGE;
    panel.Font = defaultFont;
    panel.FontSize = defaultFontSize;
    panel.TextPadding = defaultPadding;

    bool hasFilter = !string.IsNullOrEmpty(filter);
    int fixedPage = -1;
    if (hasFilter) int.TryParse(filter, out fixedPage);
    string[] filterWords = (hasFilter && fixedPage <= 0)
        ? filter.ToLower().Split(new char[]{' '}, StringSplitOptions.RemoveEmptyEntries) : null;

    var allLines = new List<string>();
    allLines.Add(filterWords != null ? "=== " + filter + " ===" : "=== Inventory Status ===");
    allLines.Add("");

    var categories = new SortedDictionary<string, List<KeyValuePair<MyItemType, double>>>();
    foreach (var kv in globalCounts) {
        string cat = "Other";
        ItemInfo info;
        if (itemDb.TryGetValue(kv.Key, out info)) cat = info.category;
        if (!categories.ContainsKey(cat))
            categories[cat] = new List<KeyValuePair<MyItemType, double>>();
        categories[cat].Add(kv);
    }
    foreach (var ct in craftTargets) {
        if (globalCounts.ContainsKey(ct.Key)) continue;
        string cat = "Other";
        ItemInfo info;
        if (itemDb.TryGetValue(ct.Key, out info)) cat = info.category;
        if (!categories.ContainsKey(cat))
            categories[cat] = new List<KeyValuePair<MyItemType, double>>();
        categories[cat].Add(new KeyValuePair<MyItemType, double>(ct.Key, 0));
    }

    foreach (var catKv in categories) {
        if (filterWords != null) {
            bool match = false;
            string catLower = catKv.Key.ToLower();
            foreach (var w in filterWords) { if (catLower.Contains(w)) { match = true; break; } }
            if (!match) continue;
        }
        allLines.Add("--- " + catKv.Key + " ---");
        catKv.Value.Sort((a, b) => a.Key.SubtypeId.CompareTo(b.Key.SubtypeId));
        foreach (var itemKv in catKv.Value) {
            string displayName = GetDisplayName(itemKv.Key);
            double target;
            string line;
            if (craftTargets.TryGetValue(itemKv.Key, out target) && target > 0) {
                double ratio = Math.Min(itemKv.Value / target, 1.0);
                string counts = FormatNumber(itemKv.Value) + "/" + FormatNumber(target);
                line = "  " + displayName.PadRight(18) + counts.PadLeft(13) + " " + MakeBar(ratio, 8);
            } else {
                line = "  " + displayName.PadRight(18) + FormatNumber(itemKv.Value).PadLeft(8);
            }
            allLines.Add(line);
        }
    }

    int linesPerPage = GetVisibleLines(panel);
    int totalPages = Math.Max(1, (int)Math.Ceiling((double)allLines.Count / linesPerPage));
    int currentPage;
    if (fixedPage > 0)
        currentPage = Math.Min(fixedPage - 1, totalPages - 1);
    else
        currentPage = (int)(DateTime.UtcNow.TimeOfDay.TotalSeconds / 3) % totalPages;

    var sb = new System.Text.StringBuilder();
    int startIdx = currentPage * linesPerPage;
    int endIdx = Math.Min(startIdx + linesPerPage, allLines.Count);
    for (int i = startIdx; i < endIdx; i++) sb.AppendLine(allLines[i]);
    if (totalPages > 1)
        sb.AppendLine("Page " + (currentPage + 1) + "/" + totalPages);
    panel.WriteText(sb.ToString());
}

void UpdateCraftDisplay(IMyTextPanel panel, string filter = "") {
    panel.ContentType = ContentType.TEXT_AND_IMAGE;
    panel.Font = defaultFont;
    panel.FontSize = defaultFontSize;
    panel.TextPadding = defaultPadding;

    bool hasFilter = !string.IsNullOrEmpty(filter);
    int fixedPage = -1;
    if (hasFilter) int.TryParse(filter, out fixedPage);
    string[] filterWords = (hasFilter && fixedPage <= 0)
        ? filter.ToLower().Split(new char[]{' '}, StringSplitOptions.RemoveEmptyEntries) : null;

    // Determine which sections to show based on filter
    bool showActivity = true, showTargets = true;
    var catFilters = new List<string>();
    if (filterWords != null) {
        showActivity = false; showTargets = false;
        foreach (var w in filterWords) {
            if ("activity".Contains(w) || "assembler".Contains(w) || "assemblers".Contains(w))
                showActivity = true;
            else if ("targets".Contains(w))
                showTargets = true;
            else { showTargets = true; catFilters.Add(w); }
        }
        if (!showActivity && !showTargets) { showActivity = true; showTargets = true; }
    }

    var allLines = new List<string>();
    allLines.Add("=== " + (filterWords != null ? "Crafting: " + filter : "Auto-Crafting") + " ===");
    allLines.Add("Assemblers: " + assemblers.Count + " | Targets: " + craftTargets.Count);
    allLines.Add("");

    // Assembler activity
    if (showActivity) {
        allLines.Add("--- Assembler Activity ---");
        foreach (var asm in assemblers) {
            string asmStatus = "Idle";
            if (asm.IsProducing) {
                var queue = new List<MyProductionItem>();
                asm.GetQueue(queue);
                if (queue.Count > 0) {
                    string bpName = queue[0].BlueprintId.SubtypeName;
                    foreach (var bpKv in blueprintMap) {
                        if (bpKv.Value.SubtypeName == bpName) {
                            string friendly;
                            if (customNames.TryGetValue(bpKv.Key, out friendly))
                                bpName = friendly;
                            else
                                bpName = DISPLAY_NAMES.TryGetValue(bpKv.Key, out friendly) ? friendly : bpKv.Key;
                            break;
                        }
                    }
                    asmStatus = bpName + " x" + queue[0].Amount;
                } else {
                    asmStatus = "Working";
                }
            } else {
                // Check if items queued but not producing (missing materials)
                var waitQ = new List<MyProductionItem>();
                asm.GetQueue(waitQ);
                if (waitQ.Count > 0)
                    asmStatus = "Waiting (" + waitQ.Count + " queued)";
            }
            string asmName = asm.CustomName;
            if (asmName.Length > 22) asmName = asmName.Substring(0, 22) + "..";
            allLines.Add("  " + asmName + ": " + asmStatus);
        }
        if (craftTargets.Count == 0) {
            allLines.Add("");
            allLines.Add("No craft targets configured.");
            allLines.Add("Set targets in [INV:Craft] CustomData.");
        }
        allLines.Add("");
    }

    // Craft targets
    if (showTargets) {
        if (craftTargets.Count == 0) {
            allLines.Add("No targets set.");
            allLines.Add("Edit [INV:Craft] panel CustomData: set values > 0");
        } else {
            allLines.Add("--- Craft Targets ---");
            string lastCat = "";
            foreach (var kv in craftTargets.OrderBy(x => {
                ItemInfo info; itemDb.TryGetValue(x.Key, out info);
                return info != null ? info.category + info.displayName : x.Key.SubtypeId;
            })) {
                ItemInfo info;
                itemDb.TryGetValue(kv.Key, out info);
                string cat = info != null ? info.category : "Other";

                if (catFilters.Count > 0) {
                    bool match = false;
                    string catLower = cat.ToLower();
                    foreach (var w in catFilters) { if (catLower.Contains(w)) { match = true; break; } }
                    if (!match) continue;
                }

                string displayName = GetDisplayName(kv.Key);
                if (cat != lastCat) {
                    allLines.Add("--- " + cat + " ---");
                    lastCat = cat;
                }

                double current = GetGlobalCount(kv.Key);
                double target = kv.Value;
                double ratio = target > 0 ? Math.Min(current / target, 1.0) : 0;
                string counts = FormatNumber(current) + "/" + FormatNumber(target);
                allLines.Add("  " + displayName.PadRight(18) + counts.PadLeft(13) + " " + MakeBar(ratio, 8));
            }
        }
    }

    // Paginate
    int linesPerPage = GetVisibleLines(panel);
    int totalPages = Math.Max(1, (int)Math.Ceiling((double)allLines.Count / linesPerPage));
    int currentPage;
    if (fixedPage > 0)
        currentPage = Math.Min(fixedPage - 1, totalPages - 1);
    else
        currentPage = (int)(DateTime.UtcNow.TimeOfDay.TotalSeconds / 3) % totalPages;

    var sb = new System.Text.StringBuilder();
    int startIdx = currentPage * linesPerPage;
    int endIdx = Math.Min(startIdx + linesPerPage, allLines.Count);
    for (int i = startIdx; i < endIdx; i++) sb.AppendLine(allLines[i]);
    if (totalPages > 1)
        sb.AppendLine("Page " + (currentPage + 1) + "/" + totalPages);
    panel.WriteText(sb.ToString());
}

void UpdateLogDisplay(IMyTextPanel panel) {
    panel.ContentType = ContentType.TEXT_AND_IMAGE;
    panel.Font = defaultFont;
    panel.FontSize = defaultFontSize;
    panel.TextPadding = defaultPadding;

    var sb = new System.Text.StringBuilder();
    sb.AppendLine("=== Inventory Manager Log ===");
    sb.AppendLine("Step: " + stepIndex + " | " + statusText);
    sb.AppendLine("");

    int maxLines = GetVisibleLines(panel) - 3;
    int count = Math.Min(actionLog.Count, maxLines);
    for (int i = 0; i < count; i++) {
        sb.AppendLine(actionLog[i]);
    }
    if (actionLog.Count == 0) sb.AppendLine("(no actions yet)");
    panel.WriteText(sb.ToString());
}

void UpdateSmeltDisplay(IMyTextPanel panel, string filter = "") {
    panel.ContentType = ContentType.TEXT_AND_IMAGE;
    panel.Font = defaultFont;
    panel.FontSize = defaultFontSize;
    panel.TextPadding = defaultPadding;

    int fixedPage = -1;
    if (!string.IsNullOrEmpty(filter)) int.TryParse(filter, out fixedPage);

    var allLines = new List<string>();
    allLines.Add("=== Ore Smelting ===");
    allLines.Add("");

    // Ingot targets
    if (ingotTargets.Count > 0) {
        allLines.Add("--- Ingot Targets ---");
        foreach (var kv in ingotTargets) {
            double current = GetGlobalCount(kv.Key);
            double target = kv.Value;
            double ratio = Math.Min(current / target, 1.0);
            bool met = current >= target;
            string name = GetDisplayName(kv.Key);
            string counts = FormatNumber(current) + "/" + FormatNumber(target);
            string mark = met ? " ok" : " <<";
            allLines.Add("  " + name.PadRight(16) + counts.PadLeft(13) + " " + MakeBar(ratio, 8) + mark);
        }
        allLines.Add("");
    } else {
        allLines.Add("No ingot targets set.");
        allLines.Add("Edit [INV:Smelt] CustomData to set targets.");
        allLines.Add("");
    }

    // Refinery status
    allLines.Add("--- Refineries (" + refineries.Count + ") ---");
    foreach (var refinery in refineries) {
        if (refinery.CustomName.Contains(TAG_MANUAL)) continue;
        var inputInv = refinery.GetInventory(0);
        var items = new List<MyInventoryItem>();
        inputInv.GetItems(items);

        string oreName = "Empty";
        double amount = 0;
        foreach (var item in items) {
            if (!item.Type.TypeId.Contains(T_ORE)) continue;
            oreName = item.Type.SubtypeId;
            amount += (double)item.Amount;
            break;
        }

        string refName = refinery.CustomName;
        if (refName.Length > 20) refName = refName.Substring(0, 20);

        if (oreName == "Empty")
            allLines.Add("  " + refName.PadRight(20) + " Empty");
        else
            allLines.Add("  " + refName.PadRight(20) + " " + oreName + " (" + FormatNumber(amount) + ")");
    }

    // Paginate
    int linesPerPage = GetVisibleLines(panel);
    int totalPages = Math.Max(1, (int)Math.Ceiling((double)allLines.Count / linesPerPage));
    int currentPage;
    if (fixedPage > 0)
        currentPage = Math.Min(fixedPage - 1, totalPages - 1);
    else
        currentPage = (int)(DateTime.UtcNow.TimeOfDay.TotalSeconds / 3) % totalPages;

    var sb = new System.Text.StringBuilder();
    int startIdx = currentPage * linesPerPage;
    int endIdx = Math.Min(startIdx + linesPerPage, allLines.Count);
    for (int i = startIdx; i < endIdx; i++) sb.AppendLine(allLines[i]);
    if (totalPages > 1)
        sb.AppendLine("Page " + (currentPage + 1) + "/" + totalPages);
    panel.WriteText(sb.ToString());
}

void UpdateWarningsDisplay(IMyTextPanel panel) {
    panel.ContentType = ContentType.TEXT_AND_IMAGE;
    panel.Font = defaultFont;
    panel.FontSize = defaultFontSize;
    panel.TextPadding = defaultPadding;

    var sb = new System.Text.StringBuilder();
    sb.AppendLine("=== Warnings & Issues ===");
    sb.AppendLine("");

    // Show current cycle warnings first, then persistent from last cycle
    var active = warnings.Count > 0 ? warnings : persistentWarnings;
    if (active.Count == 0) {
        sb.AppendLine("  No issues detected.");
    } else {
        for (int i = 0; i < active.Count; i++) {
            sb.AppendLine((i + 1) + ". " + active[i]);
        }
    }

    // Add some diagnostic info at the bottom
    sb.AppendLine("");
    sb.AppendLine("Blocks: " + inventoryBlocks.Count + " | Items: " + itemDb.Count);
    sb.AppendLine("Instructions: " + Runtime.CurrentInstructionCount + "/" + Runtime.MaxInstructionCount);
    sb.AppendLine("Runtime: " + Math.Round(Runtime.LastRunTimeMs, 3) + "ms");
    panel.WriteText(sb.ToString());
}

// ======================== FILL LEVELS ========================================

void UpdateFillLevels() {
    foreach (var kv in taggedContainers) {
        foreach (var block in kv.Value) {
            var inv = block.GetInventory(0);
            float pct = (float)inv.CurrentVolume / (float)inv.MaxVolume * 100f;
            string pctStr = "(" + pct.ToString("0.0") + "%)";

            string name = block.CustomName;
            // Remove old fill level
            int parenIdx = name.LastIndexOf('(');
            if (parenIdx > 0 && name.EndsWith("%)")) {
                name = name.Substring(0, parenIdx).TrimEnd();
            }

            string newName = name + " " + pctStr;
            if (block.CustomName != newName)
                block.CustomName = newName;
        }
    }
}

// ======================== UTILITY METHODS ====================================

int GetVisibleLines(IMyTextPanel panel) {
    float height = panel.SurfaceSize.Y;
    float padding = panel.TextPadding / 100f;
    float usable = height * (1f - 2f * padding);
    float lineHeight = panel.FontSize * 28.8f;
    int lines = (int)(usable / lineHeight);
    return Math.Max(10, lines - 1);
}

void InitStatusPanel(IMyTextPanel panel) {
    var sb = new System.Text.StringBuilder();
    sb.AppendLine("# Status Display Configuration");
    sb.AppendLine("# Use [INV:Status:Filter] in the LCD name to filter:");
    sb.AppendLine("#   Ores, Ingots, Components, Ammo, Tools, Bottles, Food");
    sb.AppendLine("# Combine filters: [INV:Status:Ores Ingots]");
    sb.AppendLine("# Fixed page: [INV:Status:1]");
    sb.AppendLine("");
    sb.AppendLine("[Rename]");
    sb.AppendLine("# Rename items on displays (SubtypeId=Custom Name):");
    sb.AppendLine("# SteelPlate=Steel");
    sb.AppendLine("# Computer=CPU");
    sb.AppendLine("# Construction=Build Parts");
    panel.CustomData = sb.ToString();
    panel.Font = defaultFont;
    panel.FontSize = defaultFontSize;
    panel.TextPadding = defaultPadding;
    panel.ContentType = ContentType.TEXT_AND_IMAGE;
}

string GetDisplayName(MyItemType type) {
    string custom;
    if (customNames.TryGetValue(type.SubtypeId, out custom)) return custom;
    ItemInfo info;
    if (itemDb.TryGetValue(type, out info)) return info.displayName;
    return type.SubtypeId;
}

IMyTerminalBlock FindItemSource(MyItemType type, IMyTerminalBlock exclude = null) {
    // Search tagged containers first, then all inventory blocks
    foreach (var kv in taggedContainers) {
        foreach (var block in kv.Value) {
            if (block == exclude) continue;
            if (block.GetInventory(0).FindItem(type) != null) return block;
        }
    }
    foreach (var block in inventoryBlocks) {
        if (block == exclude) continue;
        if (block is IMyReactor || block is IMyGasGenerator) continue;
        for (int i = 0; i < block.InventoryCount; i++) {
            if (block.GetInventory(i).FindItem(type) != null) return block;
        }
    }
    return null;
}

IMyTerminalBlock FindEmptyContainer(string preferredTag = null) {
    if (preferredTag != null && taggedContainers.ContainsKey(preferredTag)) {
        foreach (var block in taggedContainers[preferredTag]) {
            if (HasSpace(block)) return block;
        }
    }
    foreach (var block in overflowContainers) {
        if (HasSpace(block)) return block;
    }
    return null;
}

bool HasSpace(IMyTerminalBlock block) {
    var inv = block.GetInventory(0);
    return (float)inv.CurrentVolume < (float)inv.MaxVolume * 0.98f;
}

double TransferItems(MyItemType type, IMyTerminalBlock from, int fromInv,
                     IMyTerminalBlock to, int toInv, double amount) {
    var srcInv = from.GetInventory(fromInv);
    var dstInv = to.GetInventory(toInv);

    if (!srcInv.CanTransferItemTo(dstInv, type)) return 0;

    var items = new List<MyInventoryItem>();
    srcInv.GetItems(items);

    double transferred = 0;
    for (int i = items.Count - 1; i >= 0; i--) {
        if ((MyItemType)items[i].Type != type) continue;

        double available = (double)items[i].Amount;
        double toMove = Math.Min(available, amount - transferred);

        if (type.TypeId.Contains(T_INGOT) || type.TypeId.Contains(T_ORE))
            toMove = Math.Ceiling(toMove * 100) / 100; // preserve decimal precision
        else
            toMove = Math.Ceiling(toMove);

        if (srcInv.TransferItemTo(dstInv, i, null, true, (VRage.MyFixedPoint)toMove)) {
            transferred += toMove;
        }

        if (transferred >= amount) break;
    }
    return transferred;
}

void Log(string msg) {
    actionLog.Insert(0, DateTime.UtcNow.ToString("HH:mm:ss") + " " + msg);
    if (actionLog.Count > 100) actionLog.RemoveAt(100);
}

void Warn(string msg) {
    warnings.Add(msg);
}

string FormatNumber(double val) {
    double abs = Math.Abs(val);
    if (abs >= 1000000000) return (val / 1000000000).ToString("0.#") + "G";
    if (abs >= 1000000) return (val / 1000000).ToString("0.#") + "M";
    if (abs >= 100000) return (val / 1000).ToString("0.#") + "K";
    if (abs >= 10000) return (val / 1000).ToString("0.#") + "K";
    return val.ToString("#,0");
}

string MakeBar(double ratio, int width = 10) {
    int filled = (int)(ratio * width + 0.5);
    filled = Math.Max(0, Math.Min(width, filled));
    return "[" + new string('\u2588', filled) + new string('\u2591', width - filled) + "]";
}

string FormatPower(double kw) {
    double abs = Math.Abs(kw);
    if (abs >= 1000000) return (kw / 1000000).ToString("0.##") + " GW";
    if (abs >= 1000) return (kw / 1000).ToString("0.##") + " MW";
    if (abs >= 1) return kw.ToString("0.#") + " kW";
    return (kw * 1000).ToString("0.#") + " W";
}

bool FindAndInsertBottle(MyItemType bottleType, IMyInventory destInv) {
    // Search [Bottle] containers first for a bottle to insert into a generator
    if (taggedContainers.ContainsKey(TAG_BOTTLE)) {
        foreach (var block in taggedContainers[TAG_BOTTLE]) {
            var srcInv = block.GetInventory(0);
            var items = new List<MyInventoryItem>();
            srcInv.GetItems(items);
            for (int i = items.Count - 1; i >= 0; i--) {
                if ((MyItemType)items[i].Type != bottleType) continue;
                return srcInv.TransferItemTo(destInv, i, null, true, 1);
            }
        }
    }
    // Fallback: search all inventory blocks
    foreach (var block in inventoryBlocks) {
        if (block is IMyGasGenerator) continue;
        for (int inv = 0; inv < block.InventoryCount; inv++) {
            var srcInv = block.GetInventory(inv);
            var items = new List<MyInventoryItem>();
            srcInv.GetItems(items);
            for (int i = items.Count - 1; i >= 0; i--) {
                if ((MyItemType)items[i].Type != bottleType) continue;
                return srcInv.TransferItemTo(destInv, i, null, true, 1);
            }
        }
    }
    return false;
}

double GetBlockPowerDraw(IMyTerminalBlock block) {
    // Returns current power draw in kW by parsing DetailedInfo
    string info = block.DetailedInfo;
    if (string.IsNullOrEmpty(info)) return 0;

    var lines = info.Split('\n');
    foreach (var rawLine in lines) {
        string line = rawLine.Trim();
        // Look for current input lines
        int idx = line.IndexOf("Current Input:");
        if (idx < 0) idx = line.IndexOf("Required Input:");
        if (idx < 0) continue;

        // Find the colon and parse the value after it
        int colon = line.IndexOf(':', idx);
        if (colon < 0) continue;
        string valPart = line.Substring(colon + 1).Trim();

        // Split "123.45 kW" into number and unit
        var parts = valPart.Split(new char[]{' '}, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) continue;

        double value;
        if (!double.TryParse(parts[0], out value)) continue;
        string unit = parts[1].ToLower();

        if (unit == "w") return value / 1000;
        if (unit == "kw") return value;
        if (unit == "mw") return value * 1000;
        if (unit == "gw") return value * 1000000;
    }
    return 0;
}

// ======================== DATA CLASSES ========================================

class ItemInfo {
    public MyItemType type;
    public string displayName;
    public string category;

    public ItemInfo(MyItemType type) {
        this.type = type;
        this.category = "Other";

        // Look up display name from AutoLCD database
        string sub = type.SubtypeId;
        string name;
        if (DISPLAY_NAMES.TryGetValue(sub, out name)) {
            this.displayName = name;
        } else if (type.TypeId.Contains("Ore") && !sub.Contains("Scrap")) {
            this.displayName = sub + " Ore";
        } else if (type.TypeId.Contains("Ingot")) {
            this.displayName = sub == "Stone" ? "Gravel" : sub + " Ingot";
        } else {
            // CamelCase to spaced name for modded/unknown items
            var csb = new System.Text.StringBuilder();
            for (int i = 0; i < sub.Length; i++) {
                if (i > 0 && char.IsUpper(sub[i]) && i < sub.Length - 1
                    && (!char.IsUpper(sub[i - 1]) || !char.IsUpper(sub[Math.Min(i + 1, sub.Length - 1)])))
                    csb.Append(' ');
                csb.Append(sub[i]);
            }
            this.displayName = csb.ToString();
        }

        // Determine category
        string tid = type.TypeId;
        if (tid.Contains("Ore")) category = "Ores";
        else if (tid.Contains("Ingot")) category = "Ingots";
        else if (tid.Contains("Component")) category = "Components";
        else if (tid.Contains("AmmoMagazine")) category = "Ammo";
        else if (tid.Contains("OxygenContainer") || tid.Contains("GasContainer")) category = "Bottles";
        else if (tid.Contains("PhysicalGunObject")) category = "Tools";
        else if (tid.Contains("ConsumableItem")) category = "Food";
        else if (tid.Contains("Datapad")) category = "Misc";
    }
}

class CraftOrder {
    public MyDefinitionId blueprint;
    public int amount;
    public MyItemType itemType;
    public double priority;
}
