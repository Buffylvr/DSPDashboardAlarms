using System.Collections.Generic;
using System.Diagnostics;

namespace DashboardAlarms
{
    /// <summary>
    /// Counts the items stock alarms watch, without the game's ProductionExtraInfoCalculator.
    ///
    /// The game's recount does one whole planet per tick and works out everything the statistics window can show
    /// (machine reference speeds, every item's storage). On big saves that is ~0.4 ms a tick on average and up to
    /// ~50 ms on the tick that reaches a big planet (a visible stutter every StockRefreshSeconds).
    ///
    /// This counter looks only for the watched items, in exactly the places the game's recount looks (same
    /// categories, same rules: CalculateFactory + CalculatePlayerStorageCount), and spreads the work over frames
    /// with a fixed time budget, so no frame pays more than ~BudgetMs. A pass over all needed planets publishes one
    /// snapshot; alarms read their sums from the last finished snapshot.
    /// </summary>
    internal static class StockCounter
    {
        public static double BudgetMs = 0.15;

        private const int StageCount = 17;
        private const int CheckEvery = 256; // entities between clock checks

        // Item -> slot. Item ids are below 12000 in the game; anything else is ignored.
        private const int MaxItemId = 12000;
        private static readonly int[] slotOf = new int[MaxItemId];
        private static readonly List<int> items = new List<int>();

        // Pass in progress
        private static bool running;
        private static readonly List<int> factories = new List<int>();
        private static int fPos, stage, cursor, sub;
        private static readonly Dictionary<int, long[]> counting = new Dictionary<int, long[]>();
        private static long budgetTicks;
        private static long startStamp;
        private static int sinceCheck;

        // Last finished pass
        private static Dictionary<int, long[]> done = new Dictionary<int, long[]>();
        private static long[] donePlayer = new long[0];
        private static List<int> doneItems = new List<int>();
        private static int[] doneSlotOf = new int[MaxItemId];

        public static bool Running => running;
        public static int Generation { get; private set; }

        public static void Reset()
        {
            running = false;
            counting.Clear();
            done = new Dictionary<int, long[]>();
            donePlayer = new long[0];
            doneItems = new List<int>();
            doneSlotOf = new int[MaxItemId];
            Generation = 0;
        }

        /// <summary>Start a pass over these factories for these items (ignored while one is running).</summary>
        public static void Begin(IEnumerable<int> wantItems, IEnumerable<int> wantFactories)
        {
            if (running)
            {
                return;
            }
            for (int i = 0; i < items.Count; i++)
            {
                slotOf[items[i]] = 0;
            }
            items.Clear();
            foreach (int id in wantItems)
            {
                if (id > 0 && id < MaxItemId && slotOf[id] == 0)
                {
                    items.Add(id);
                    slotOf[id] = items.Count; // 1-based; 0 = not watched
                }
            }
            factories.Clear();
            var seen = new HashSet<int>();
            foreach (int f in wantFactories)
            {
                if (f >= 0 && seen.Add(f))
                {
                    factories.Add(f);
                }
            }
            if (items.Count == 0)
            {
                return;
            }
            counting.Clear();
            fPos = 0;
            stage = 0;
            cursor = 1;
            sub = 0;
            running = true;
        }

        /// <summary>Work for at most BudgetMs. Returns true when a pass finished on this call.</summary>
        public static bool Step(GameData data)
        {
            if (!running || data == null)
            {
                return false;
            }
            budgetTicks = (long)(BudgetMs * Stopwatch.Frequency / 1000.0);
            startStamp = Stopwatch.GetTimestamp();
            sinceCheck = 0;
            while (fPos < factories.Count)
            {
                int fi = factories[fPos];
                PlanetFactory f = fi < data.factoryCount ? data.factories[fi] : null;
                if (f == null)
                {
                    NextFactory();
                    continue;
                }
                if (!counting.TryGetValue(fi, out long[] acc))
                {
                    counting[fi] = acc = new long[items.Count];
                }
                bool finished;
                try
                {
                    finished = CountStage(f, acc);
                }
                catch
                {
                    finished = true; // pools changed under us (build/dismantle): skip the rest of this stage
                }
                if (finished)
                {
                    stage++;
                    cursor = 1;
                    sub = 0;
                    if (stage >= StageCount)
                    {
                        NextFactory();
                    }
                }
                if (OutOfTime(true))
                {
                    return false;
                }
            }
            Publish(data);
            return true;
        }

        private static void NextFactory()
        {
            fPos++;
            stage = 0;
            cursor = 1;
            sub = 0;
        }

        private static bool OutOfTime(bool force = false)
        {
            if (!force && ++sinceCheck < CheckEvery)
            {
                return false;
            }
            sinceCheck = 0;
            return Stopwatch.GetTimestamp() - startStamp >= budgetTicks;
        }

        private static void Add(long[] acc, int itemId, long count)
        {
            if (itemId > 0 && itemId < MaxItemId && count > 0)
            {
                int s = slotOf[itemId];
                if (s > 0)
                {
                    acc[s - 1] += count;
                }
            }
        }

        private static bool Watched(int itemId) => itemId > 0 && itemId < MaxItemId && slotOf[itemId] > 0;

        /// <summary>Counts one stage from cursor on. Returns true when the stage is complete, false when out of time.</summary>
        private static bool CountStage(PlanetFactory f, long[] acc)
        {
            FactorySystem fs = f.factorySystem;
            switch (stage)
            {
                case 0: // assemblers: served inputs and produced outputs
                {
                    AssemblerComponent[] pool = fs.assemblerPool;
                    for (; cursor < fs.assemblerCursor; cursor++)
                    {
                        if (OutOfTime()) return false;
                        ref AssemblerComponent a = ref pool[cursor];
                        if (a.id != cursor || a.recipeId <= 0 || a.recipeExecuteData == null) continue;
                        int[] req = a.recipeExecuteData.requires;
                        for (int k = 0; k < req.Length; k++)
                        {
                            if (a.served[k] > 0) Add(acc, req[k], a.served[k]);
                        }
                        int[] prod = a.recipeExecuteData.products;
                        for (int k = 0; k < prod.Length; k++)
                        {
                            if (a.produced[k] > 0) Add(acc, prod[k], a.produced[k]);
                        }
                    }
                    return true;
                }
                case 1: // labs: matrix-making labs like assemblers, research labs their matrices (in 1/3600 units)
                {
                    LabComponent[] pool = fs.labPool;
                    int[] matrixPoints = LabComponent.matrixPoints;
                    for (; cursor < fs.labCursor; cursor++)
                    {
                        if (OutOfTime()) return false;
                        ref LabComponent l = ref pool[cursor];
                        if (l.id != cursor) continue;
                        if (l.matrixMode)
                        {
                            if (l.recipeExecuteData == null) continue;
                            int[] req = l.recipeExecuteData.requires;
                            for (int k = 0; k < req.Length; k++)
                            {
                                if (l.served[k] > 0) Add(acc, req[k], l.served[k]);
                            }
                            int[] prod = l.recipeExecuteData.products;
                            for (int k = 0; k < prod.Length; k++)
                            {
                                if (l.produced[k] > 0) Add(acc, prod[k], l.produced[k]);
                            }
                        }
                        else if (l.researchMode)
                        {
                            for (int k = 0; k < matrixPoints.Length; k++)
                            {
                                if (l.matrixServed[k] >= 3600) Add(acc, LabComponent.matrixIds[k], l.matrixServed[k] / 3600);
                            }
                        }
                    }
                    return true;
                }
                case 2: // miners' output buffers
                {
                    MinerComponent[] pool = fs.minerPool;
                    for (; cursor < fs.minerCursor; cursor++)
                    {
                        if (OutOfTime()) return false;
                        if (pool[cursor].id == cursor && pool[cursor].productId > 0 && pool[cursor].productCount > 0)
                            Add(acc, pool[cursor].productId, pool[cursor].productCount);
                    }
                    return true;
                }
                case 3: // fractionators
                {
                    FractionatorComponent[] pool = fs.fractionatorPool;
                    for (; cursor < fs.fractionatorCursor; cursor++)
                    {
                        if (OutOfTime()) return false;
                        ref FractionatorComponent c = ref pool[cursor];
                        if (c.id != cursor) continue;
                        if (c.fluidId > 0 && (c.fluidInputCount > 0 || c.fluidOutputCount > 0))
                            Add(acc, c.fluidId, c.fluidInputCount + c.fluidOutputCount);
                        if (c.productId > 0 && c.productOutputCount > 0)
                            Add(acc, c.productId, c.productOutputCount);
                    }
                    return true;
                }
                case 4: // EM rail ejectors
                {
                    EjectorComponent[] pool = fs.ejectorPool;
                    for (; cursor < fs.ejectorCursor; cursor++)
                    {
                        if (OutOfTime()) return false;
                        if (pool[cursor].id == cursor && pool[cursor].bulletId > 0 && pool[cursor].bulletCount > 0)
                            Add(acc, pool[cursor].bulletId, pool[cursor].bulletCount);
                    }
                    return true;
                }
                case 5: // vertical launching silos
                {
                    SiloComponent[] pool = fs.siloPool;
                    for (; cursor < fs.siloCursor; cursor++)
                    {
                        if (OutOfTime()) return false;
                        if (pool[cursor].id == cursor && pool[cursor].bulletId > 0 && pool[cursor].bulletCount > 0)
                            Add(acc, pool[cursor].bulletId, pool[cursor].bulletCount);
                    }
                    return true;
                }
                case 6: // generators: fuel, product (ray receiver lenses out), catalyst (lens in)
                {
                    PowerSystem ps = f.powerSystem;
                    PowerGeneratorComponent[] pool = ps.genPool;
                    for (; cursor < ps.genCursor; cursor++)
                    {
                        if (OutOfTime()) return false;
                        ref PowerGeneratorComponent g = ref pool[cursor];
                        if (g.id != cursor) continue;
                        if (g.fuelId > 0 && g.fuelCount > 0) Add(acc, g.fuelId, g.fuelCount);
                        if (g.productId > 0 && g.productCount > 0f) Add(acc, g.productId, (int)g.productCount);
                        if (g.catalystId > 0 && g.catalystCount > 0) Add(acc, g.catalystId, g.catalystCount);
                    }
                    return true;
                }
                case 7: // energy exchangers
                {
                    PowerSystem ps = f.powerSystem;
                    PowerExchangerComponent[] pool = ps.excPool;
                    for (; cursor < ps.excCursor; cursor++)
                    {
                        if (OutOfTime()) return false;
                        ref PowerExchangerComponent e = ref pool[cursor];
                        if (e.id != cursor) continue;
                        if (e.emptyId > 0 && e.emptyCount > 0) Add(acc, e.emptyId, e.emptyCount);
                        if (e.fullId > 0 && e.fullCount > 0) Add(acc, e.fullId, e.fullCount);
                    }
                    return true;
                }
                case 8: // belts: walk each cargo path's buffer like the game (sub = position inside the current path)
                {
                    CargoTraffic ct = f.cargoTraffic;
                    CargoPath[] pathPool = ct.pathPool;
                    Cargo[] cargoPool = ct.container.cargoPool;
                    for (; cursor < ct.pathCursor; cursor++, sub = 0)
                    {
                        CargoPath p = pathPool[cursor];
                        if (p == null || p.id != cursor) continue;
                        byte[] buffer = p.buffer;
                        int len = p.pathLength;
                        int n = sub;
                        while (n < len)
                        {
                            if (OutOfTime())
                            {
                                sub = n;
                                return false;
                            }
                            byte b = buffer[n];
                            if (b == 0)
                            {
                                n += 5;
                                continue;
                            }
                            if (b == 250 || (246 <= b && b < 250))
                            {
                                if (b != 250) n += 250 - b;
                                int c = buffer[n + 1] - 1 + (buffer[n + 2] - 1) * 100 + (buffer[n + 3] - 1) * 10000 + (buffer[n + 4] - 1) * 1000000;
                                if (cargoPool[c].item > 0 && cargoPool[c].stack > 0) Add(acc, cargoPool[c].item, cargoPool[c].stack);
                                n += 10;
                                continue;
                            }
                            break; // corrupt buffer: the game asserts here; stop this path
                        }
                    }
                    return true;
                }
                case 9: // spray coaters: loaded proliferator, in whole items
                {
                    CargoTraffic ct = f.cargoTraffic;
                    SpraycoaterComponent[] pool = ct.spraycoaterPool;
                    for (; cursor < ct.spraycoaterCursor; cursor++)
                    {
                        if (OutOfTime()) return false;
                        ref SpraycoaterComponent s = ref pool[cursor];
                        if (s.id == cursor && s.incItemId > 0 && s.incSprayTimes > 0 && s.incCount >= s.incSprayTimes)
                            Add(acc, s.incItemId, s.incCount / s.incSprayTimes);
                    }
                    return true;
                }
                case 10: // storage boxes
                {
                    FactoryStorage st = f.factoryStorage;
                    StorageComponent[] pool = st.storagePool;
                    for (; cursor < st.storageCursor; cursor++)
                    {
                        if (OutOfTime()) return false;
                        StorageComponent c = pool[cursor];
                        if (c == null || c.id != cursor) continue;
                        StorageComponent.GRID[] g = c.grids;
                        for (int k = 0; k < c.size; k++)
                        {
                            if (g[k].count > 0 && Watched(g[k].itemId)) Add(acc, g[k].itemId, g[k].count);
                        }
                    }
                    return true;
                }
                case 11: // tanks
                {
                    FactoryStorage st = f.factoryStorage;
                    TankComponent[] pool = st.tankPool;
                    for (; cursor < st.tankCursor; cursor++)
                    {
                        if (OutOfTime()) return false;
                        if (pool[cursor].id == cursor && pool[cursor].fluidId > 0 && pool[cursor].fluidCount > 0)
                            Add(acc, pool[cursor].fluidId, pool[cursor].fluidCount);
                    }
                    return true;
                }
                case 12: // logistics distributors: bots in flight and held packages
                {
                    PlanetTransport tr = f.transport;
                    DispenserComponent[] pool = tr.dispenserPool;
                    for (; cursor < tr.dispenserCursor; cursor++)
                    {
                        if (OutOfTime()) return false;
                        DispenserComponent d = pool[cursor];
                        if (d == null || d.id != cursor) continue;
                        CourierData[] w = d.workCourierDatas;
                        for (int k = 0; k < d.workCourierCount; k++)
                        {
                            if (w[k].itemId > 0 && w[k].itemCount > 0) Add(acc, w[k].itemId, w[k].itemCount);
                        }
                        DispenserStore[] h = d.holdupPackage;
                        for (int k = 0; k < d.holdupItemCount; k++)
                        {
                            Add(acc, h[k].itemId, h[k].count);
                        }
                    }
                    return true;
                }
                case 13: // stations: slots, drones' cargo, warpers, drones and vessels as items
                {
                    PlanetTransport tr = f.transport;
                    StationComponent[] pool = tr.stationPool;
                    for (; cursor < tr.stationCursor; cursor++)
                    {
                        if (OutOfTime()) return false;
                        StationComponent s = pool[cursor];
                        if (s == null || s.id != cursor) continue;
                        StationStore[] store = s.storage;
                        for (int k = 0; k < store.Length; k++)
                        {
                            if (store[k].itemId > 0 && store[k].count > 0) Add(acc, store[k].itemId, store[k].count);
                        }
                        DroneData[] dr = s.workDroneDatas;
                        for (int k = 0; k < s.workDroneCount; k++)
                        {
                            if (dr[k].itemId > 0 && dr[k].itemCount > 0) Add(acc, dr[k].itemId, dr[k].itemCount);
                        }
                        if (s.warperCount > 0) Add(acc, 1210, s.warperCount);
                        if (s.idleDroneCount > 0 || s.workDroneCount > 0) Add(acc, 5001, s.idleDroneCount + s.workDroneCount);
                        if (s.idleShipCount > 0 || s.workShipCount > 0) Add(acc, 5002, s.idleShipCount + s.workShipCount);
                    }
                    return true;
                }
                case 14: // sorters' hands
                {
                    InserterComponent[] pool = fs.inserterPool;
                    for (; cursor < fs.inserterCursor; cursor++)
                    {
                        if (OutOfTime()) return false;
                        if (pool[cursor].id == cursor && pool[cursor].itemId > 0 && pool[cursor].itemCount > 0)
                            Add(acc, pool[cursor].itemId, pool[cursor].itemCount);
                    }
                    return true;
                }
                case 15: // turrets' ammo
                {
                    TurretComponent[] pool = f.defenseSystem.turrets.buffer;
                    int n = f.defenseSystem.turrets.cursor;
                    for (; cursor < n; cursor++)
                    {
                        if (OutOfTime()) return false;
                        if (pool[cursor].id == cursor && pool[cursor].itemId > 0 && pool[cursor].itemCount > 0)
                            Add(acc, pool[cursor].itemId, pool[cursor].itemCount);
                    }
                    return true;
                }
                case 16: // battlefield analysis bases' fighters
                {
                    CombatModuleComponent[] pool = f.combatGroundSystem.combatModules.buffer;
                    int n = f.combatGroundSystem.combatModules.cursor;
                    for (; cursor < n; cursor++)
                    {
                        if (OutOfTime()) return false;
                        CombatModuleComponent m = pool[cursor];
                        if (m == null || m.id != cursor) continue;
                        ModuleFighter[] fighters = m.moduleFleets[0].fighters;
                        for (int k = 0; k < fighters.Length; k++)
                        {
                            if (fighters[k].itemId > 0 && fighters[k].count > 0) Add(acc, fighters[k].itemId, fighters[k].count);
                        }
                    }
                    return true;
                }
                default:
                    return true;
            }
        }

        private static void CountGrid(StorageComponent s, long[] acc)
        {
            if (s?.grids == null) return;
            StorageComponent.GRID[] g = s.grids;
            for (int i = 0; i < s.size && i < g.Length; i++)
            {
                if (g[i].count > 0) Add(acc, g[i].itemId, g[i].count);
            }
        }

        private static void CountFleets(ModuleFleet[] fleets, long[] acc)
        {
            if (fleets == null) return;
            for (int i = 0; i < fleets.Length; i++)
            {
                ModuleFighter[] fighters = fleets[i].fighters;
                if (fighters == null) continue;
                for (int k = 0; k < fighters.Length; k++)
                {
                    if (fighters[k].count > 0) Add(acc, fighters[k].itemId, fighters[k].count);
                }
            }
        }

        /// <summary>The player's share, as CalculatePlayerStorageCount counts it (cheap: done in one go).</summary>
        private static long[] CountPlayer(GameData data)
        {
            var acc = new long[items.Count];
            try
            {
                Player p = data.mainPlayer;
                CountGrid(p.package, acc);
                DeliveryPackage.GRID[] dg = p.deliveryPackage.grids;
                for (int i = 0; i < dg.Length; i++)
                {
                    if (dg[i].count > 0) Add(acc, dg[i].itemId, dg[i].count);
                }
                CountGrid(p.mecha.reactorStorage, acc);
                CountGrid(p.mecha.warpStorage, acc);
                CountGrid(p.mecha.ammoStorage, acc);
                CountGrid(p.mecha.bombStorage, acc);
                CountGrid(p.mecha.fighterStorage, acc);
                CountFleets(p.mecha.groundCombatModule.moduleFleets, acc);
                CountFleets(p.mecha.spaceCombatModule.moduleFleets, acc);
                if (p.inhandItemId > 0 && p.inhandItemCount > 0) Add(acc, p.inhandItemId, p.inhandItemCount);
            }
            catch
            {
            }
            return acc;
        }

        private static void Publish(GameData data)
        {
            running = false;
            donePlayer = CountPlayer(data);
            done = new Dictionary<int, long[]>(counting);
            counting.Clear();
            doneItems = new List<int>(items);
            doneSlotOf = (int[])slotOf.Clone();
            Generation++;
        }

        /// <summary>
        /// Stock of one item over the given factories, as the storage chart totals it (player included where the
        /// chart includes it). False if the last pass didn't cover this item or all of these factories.
        /// </summary>
        public static bool TryRead(int itemId, List<int> factoryIndices, bool includePlayer, out double stock)
        {
            stock = 0;
            if (itemId <= 0 || itemId >= MaxItemId)
            {
                return false;
            }
            int s = doneSlotOf[itemId];
            if (s <= 0)
            {
                return false;
            }
            long total = 0;
            foreach (int fi in factoryIndices)
            {
                if (!done.TryGetValue(fi, out long[] acc))
                {
                    return false;
                }
                total += acc[s - 1];
            }
            if (includePlayer)
            {
                total += donePlayer[s - 1];
            }
            stock = total;
            return true;
        }
    }
}
