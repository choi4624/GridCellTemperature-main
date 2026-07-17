using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Verse;

namespace GridCellTemperature.Core
{
	public class TemperatureGrid : IExposable
	{
		public static readonly ConcurrentDictionary<int, TemperatureGrid> temperatureGrids = new();

		internal static int MainThreadId = -1;

		private readonly object _roomTempLock = new();

		/// <summary>
		/// Calibrated so conductance 1.0 (air-like) matches the old 4-neighbor 0.2 step.
		/// Values above 1 converge faster without oscillation.
		/// </summary>
		private const float ExchangeSharpness = 1.609437912f;

		private readonly float[] _temperatures1;

		private readonly float[] _temperatures2;

		private readonly bool[] _airCellGrid;

		private readonly bool[] _outdoorCellGrid;

		private readonly float?[] _ventilationGrids;

		private readonly float?[] _wallThermalCoeffs;

		private readonly float[] _pushHeatGrid;

		private readonly HashSet<Building> _thermalSourceBuildings = [];

		private readonly HashSet<Building> _ventBuildings = [];

		private readonly List<VentLink> _ventLinks = [];

		private readonly Dictionary<int, int> _roomUnionParent = [];

		private readonly HashSet<int> _outdoorLeakingRoomRoots = [];

		private readonly Queue<(IntVec3 cell, float energy)> _pushHeatWaitQueue = [];

		private int _currentIndex = 0;

		private readonly Map _map;

		private bool _dataLock = false;

		private sealed class RoomTemperature
		{
			public float Temperature = 0;
			public float TemperatureOffset = 0f;
			public readonly List<IntVec3> Cells = [];
			public bool IsValid = false;
		}

		private struct VentEndpoint
		{
			public IntVec3 Cell;
			public int RoomId;
			public bool IsOutdoor;
			public bool IsValid;
		}

		private struct VentLink
		{
			public Building Building;
			public VentEndpoint A;
			public VentEndpoint B;
			public float Multiplier;
		}

		private readonly Dictionary<int, RoomTemperature> _roomTemperatures = [];
		
		private readonly Queue<(int roomId, float temperature)> _roomTemperaturesWaitQueue = [];

		private readonly Dictionary<int, float> _roomTempReadCache = [];

		private int _roomTempReadCacheTick = -1;

		private const float MaxTemperature = 1000f;
		private const float MinTemperature = -273.15f;

		private bool _resetTemperatureFlag = false;

		private string _cachedOriginTemperatureString;

		private float _cachedCellTemperatureStringForTemperature;
		private string _cachedCellTemperatureString;

		private string _cachedFinalTemperatureString;

		private float _outdoorTemperatureOffset = 0f;
		private int _indoorCellCount = 0;
		private int _outdoorCellCount = 0;

		private static bool _isRunningSimulation = false;
		private static float _tickStart = 0f;
		private static float _tickTime = 0f;

		public Map Map
		{
			get { return _map; }
		}

		private float[] CurrentTemperatures
		{
			get
			{
				if (_currentIndex == 0)
				{
					return _temperatures1;
				}
				else
				{
					return _temperatures2;
				}
			}
		}

		private float[] NextTemperatures
		{
			get
			{
				if (_currentIndex == 0)
				{
					return _temperatures2;
				}
				else
				{
					return _temperatures1;
				}
			}
		}
		public TemperatureGrid(Map map)
		{
			if (MainThreadId < 0)
			{
				MainThreadId = Thread.CurrentThread.ManagedThreadId;
			}

			this._map = map;
			var num = map.cellIndices.NumGridCells;
			_temperatures1 = new float[num];
			_temperatures2 = new float[num];
			_airCellGrid = new bool[num];
			_outdoorCellGrid = new bool[num];
			_ventilationGrids = new float?[num];
			_wallThermalCoeffs = new float?[num];
			_pushHeatGrid = new float[num];

			temperatureGrids[map.uniqueID] = this;

			_resetTemperatureFlag = true;
		}

		public static TemperatureGrid GetTemperatureGrid(Map map)
		{
			if (map != null && temperatureGrids.TryGetValue(map.uniqueID, out var grid))
			{
				return grid;
			}

			return null;
		}

		public float BaseOutdoorTemperature => _map.mapTemperature.OutdoorTemp;

		public float OutdoorTemperatureOffset => _outdoorTemperatureOffset;

		public float EffectiveOutdoorTemperature => BaseOutdoorTemperature + _outdoorTemperatureOffset;

		public float OutdoorThermalMass =>
			Mathf.Max(1f, _outdoorCellCount * Settings.outdoorHeatCapacityPerCell.Value);

		public int OutdoorCellCount => _outdoorCellCount;

		public int IndoorCellCount => _indoorCellCount;

		public void OnFinalizeInit()
		{
			if (!_resetTemperatureFlag)
			{
				return;
			}
			_resetTemperatureFlag = false;

			var cellIndices = _map.cellIndices;
			// 모드가 중간에 추가되었으면 기존 온도로 초기화 시켜준다
			var outdoorTemperature = EffectiveOutdoorTemperature;
			var temperatures = CurrentTemperatures;
			for (var i = 0; i < temperatures.Length; i++)
			{
				temperatures[i] = outdoorTemperature;
			}
			foreach (var room in _map.regionGrid.AllRooms)
			{
				if (room.UsesOutdoorTemperature)
				{
					continue;
				}

				var roomTemperature = room.Temperature;
				foreach (var cell in room.Cells)
				{
					var index = cellIndices.CellToIndex(cell);
					temperatures[index] = roomTemperature;
				}
			}
		}

		public static void RunTemperatureSimulation()
		{
			if (_isRunningSimulation)
			{
				return;
			}
			_isRunningSimulation = true;

			if (Settings.viewSimTickTime.Value)
			{
				_tickStart = Time.realtimeSinceStartup;
			}

			foreach (var (map, grid) in temperatureGrids)
			{
				grid.PreSimulationTick();
			}

			Task.Run(AsyncTemperatureSimulation);
		}

		private static Task AsyncTemperatureSimulation()
		{
			try
			{
				List<Task> tasks = [];
				foreach (var (map, grid) in temperatureGrids)
				{
					tasks.Add(grid.AsyncSimulationTick());
				}

				Task.WaitAll([.. tasks]);
			}
			catch (Exception e)
			{
				Mod.Warning(e.ToString());
			}
			finally
			{
				_isRunningSimulation = false;
			}

			if (Settings.viewSimTickTime.Value)
			{
				_tickTime = Time.realtimeSinceStartup - _tickStart;
			}

			return Task.CompletedTask;
		}

		public void GetTemperatureString(ref string __result)
		{
			var c = UI.MouseCell();

			if (c.x < 0 || c.z < 0 || c.x >= Map.Size.x || c.z >= Map.Size.z)
			{
				return;
			}

			var cellTemperature = GetTemperature(c);

			var cellTemperature1 = Mathf.RoundToInt(GenTemperature.CelsiusTo(_cachedCellTemperatureStringForTemperature, Prefs.TemperatureMode));
			var cellTemperature2 = Mathf.RoundToInt(GenTemperature.CelsiusTo(cellTemperature, Prefs.TemperatureMode));

			var isDirtyText = _cachedOriginTemperatureString != __result;
			_cachedOriginTemperatureString = __result;

			if (cellTemperature1 != cellTemperature2)
			{
				_cachedCellTemperatureStringForTemperature = cellTemperature;
				_cachedCellTemperatureString = cellTemperature.ToStringTemperature("F0");

				isDirtyText = true;
			}

			if (isDirtyText)
			{
				_cachedFinalTemperatureString = _cachedCellTemperatureString + " | " + _cachedOriginTemperatureString;
			}


			if (Settings.viewSimTickTime.Value)
			{
				__result = $"{_tickTime:F4} | {_cachedFinalTemperatureString}";
			}
			else
			{
				__result = _cachedFinalTemperatureString;
			}

			if (Prefs.DevMode)
			{
				__result += "\n" + GetDevOutdoorDebugString(cellTemperature);
			}
		}

		private string GetDevOutdoorDebugString(float cellTemperature)
		{
			var line1 = "GridCellTemperature.DevOutdoorTemperatureLine1".Translate(
				BaseOutdoorTemperature.ToStringTemperature("F1"),
				Mathf.RoundToInt(OutdoorThermalMass).ToString());
			var line2 = "GridCellTemperature.DevOutdoorTemperatureLine2".Translate(
				FormatSignedTemperature(OutdoorTemperatureOffset),
				cellTemperature.ToStringTemperature("F1"),
				EffectiveOutdoorTemperature.ToStringTemperature("F1"));
			return line1 + "\n" + line2;
		}

		private static string FormatSignedTemperature(float celsius)
		{
			var text = celsius.ToStringTemperature("F2");
			return celsius > 0f ? "+" + text : text;
		}

		public static float GetTemperature(Map map, IntVec3 cell)
		{
			var grid = GetTemperatureGrid(map);
			if (grid == null)
			{
				return map.mapTemperature.OutdoorTemp;
			}

			return grid.GetTemperature(cell);
		}
		public float GetTemperature(IntVec3 cell)
		{
			var index = CellIndicesUtility.CellToIndex(cell, _map.Size.x);
			return CurrentTemperatures[index];
		}

		public static float GetRoomAverageTemperature(Map map, int roomId)
		{
			var grid = GetTemperatureGrid(map);
			if (grid == null)
			{
				return map.mapTemperature.OutdoorTemp;
			}

			return grid.GetRoomAverageTemperature(roomId);
		}
		public float GetRoomAverageTemperature(int roomId)
		{
			var onMainThread = Thread.CurrentThread.ManagedThreadId == MainThreadId;

			lock (_roomTempLock)
			{
				if (onMainThread)
				{
					EnsureRoomTempReadCacheTickUnsafe();

					if (_roomTempReadCache.TryGetValue(roomId, out var cached))
					{
						return cached;
					}
				}

				var temperature = ReadRoomAverageTemperatureUncached(roomId);

				if (onMainThread)
				{
					_roomTempReadCache[roomId] = temperature;
				}

				return temperature;
			}
		}

		private float ReadRoomAverageTemperatureUncached(int roomId)
		{
			if (_roomTemperatures.TryGetValue(roomId, out var item))
			{
				return item.Temperature;
			}

			return EffectiveOutdoorTemperature;
		}

		public void InvalidateRoomTemperatureReadCache()
		{
			lock (_roomTempLock)
			{
				_roomTempReadCache.Clear();
				_roomTempReadCacheTick = -1;
			}
		}

		private void EnsureRoomTempReadCacheTickUnsafe()
		{
			var tick = Find.TickManager.TicksGame;
			if (tick == _roomTempReadCacheTick)
			{
				return;
			}

			_roomTempReadCache.Clear();
			_roomTempReadCacheTick = tick;
		}

		public void SetRoomAverageTemperature(int roomId, float temperature)
		{
			if (_dataLock)
			{
				_roomTemperaturesWaitQueue.Enqueue((roomId, temperature));
				return;
			}

			lock (_roomTempLock)
			{
				_roomTempReadCache.Remove(roomId);

				if (_roomTemperatures.TryGetValue(roomId, out var item))
				{
					// 초기화 상황이 아니면 세팅된 온도의 차이만큼 방 전체온도를 낮춘다
					var d = temperature - item.Temperature;
					item.TemperatureOffset += d;
					return;
				}

				item = new RoomTemperature();
				_roomTemperatures.Add(roomId, item);
				item.Temperature = temperature;
			}
		}

		public static void PushHeat(Map map, IntVec3 cell, float energy)
		{
			var grid = GetTemperatureGrid(map);
			if (grid == null)
			{
				return;
			}

			grid.PushHeat(cell, energy);
		}

		public void PushHeat(IntVec3 cell, float energy)
		{
			// nexttick이 비동기로 처리되어서 처리중이면 끝날때 까지 기다렸다가 반영함
			if (_dataLock)
			{
				_pushHeatWaitQueue.Enqueue((cell, energy));
				return;
			}

			var index = CellToIndex(cell.x, cell.z, _map.Size);
			if (index == null)
			{
				return;
			}

			var baseHeatTransferCoefficient = Settings.baseHeatTransferCoefficient.Value;
			_pushHeatGrid[index.Value] += energy / baseHeatTransferCoefficient * baseHeatTransferCoefficient;
		}

		public void PruneThermalSources()
		{
			_thermalSourceBuildings.RemoveWhere(b => b == null || !b.Spawned);
		}

		public IEnumerable<Building> ThermalSources => _thermalSourceBuildings;

		public void RegisterThermalSource(Building building)
		{
			if (building != null)
			{
				_thermalSourceBuildings.Add(building);
			}
		}

		public void UnregisterThermalSource(Building building)
		{
			if (building != null)
			{
				_thermalSourceBuildings.Remove(building);
			}
		}

		public void RegisterVent(Building building)
		{
			if (building != null)
			{
				_ventBuildings.Add(building);
			}
		}

		public void UnregisterVent(Building building)
		{
			if (building != null)
			{
				_ventBuildings.Remove(building);
			}
		}

		public string GetVentLinkInspectInfo(Building building)
		{
			if (building == null)
			{
				return null;
			}

			for (var i = 0; i < _ventLinks.Count; i++)
			{
				var link = _ventLinks[i];
				if (link.Building != building)
				{
					continue;
				}

				if (link.A.IsOutdoor && link.B.IsOutdoor)
				{
					return "GridCellTemperature.ThermalVentOutdoorOutdoor".Translate();
				}

				if (link.A.IsOutdoor || link.B.IsOutdoor)
				{
					return "GridCellTemperature.ThermalVentIndoorOutdoor".Translate();
				}

				return "GridCellTemperature.ThermalVentIndoorMerge".Translate();
			}

			return null;
		}

		public static void SetVentilationCell(Map map, IntVec3 c, float? value)
		{
			var grid = GetTemperatureGrid(map);
			if (grid == null)
			{
				return;
			}

			grid.SetVentilationCell(c, value);
		}

		public void SetVentilationCell(IntVec3 c, float? value)
		{
			SetThermalExchange(c, value);
		}

		public void SetThermalExchange(IntVec3 c, float? value)
		{
			var index = CellIndicesUtility.CellToIndex(c, _map.Size.x);
			_ventilationGrids[index] = value;
		}

		public void SetWallThermalCoeff(IntVec3 c, float? value)
		{
			var index = CellIndicesUtility.CellToIndex(c, _map.Size.x);
			_wallThermalCoeffs[index] = value;
		}

		public void ExposeData()
		{
			if (Scribe.mode == LoadSaveMode.LoadingVars)
			{
				_resetTemperatureFlag = false;
			}

			var curTemperatures = CurrentTemperatures;
			var temperatures = new float[curTemperatures.Length];

			Array.Copy(curTemperatures, temperatures, curTemperatures.Length);

			const float ExposeConstant = 100f;
			MapExposeUtility.ExposeInt(_map, (IntVec3 c) => (int)(temperatures[_map.cellIndices.CellToIndex(c)] * ExposeConstant), delegate (IntVec3 c, int val)
			{
				temperatures[_map.cellIndices.CellToIndex(c)] = val / ExposeConstant;
			}, "gridTemperatures");

			Scribe_Values.Look(ref _outdoorTemperatureOffset, "outdoorTemperatureOffset", 0f);

			Array.Copy(temperatures, curTemperatures, temperatures.Length);
		}

		protected void PreSimulationTick()
		{
			var mapSizeX = _map.Size.x;

			foreach (var (roomId, roomTemperature) in _roomTemperatures)
			{
				roomTemperature.IsValid = false;
			}

			Array.Clear(_airCellGrid, 0, _airCellGrid.Length);
			Array.Clear(_outdoorCellGrid, 0, _outdoorCellGrid.Length);
			_indoorCellCount = 0;
			_outdoorCellCount = 0;

			foreach (var room in _map.regionGrid.AllRooms)
			{
				var cells = room.Cells;
				var isOutdoorRoom = room.UsesOutdoorTemperature || room.PsychologicallyOutdoors;

				if (!isOutdoorRoom)
				{
					if (!_roomTemperatures.TryGetValue(room.ID, out RoomTemperature roomTemperature))
					{
						roomTemperature = new RoomTemperature();
						_roomTemperatures.Add(room.ID, roomTemperature);
					}

					roomTemperature.IsValid = true;
					roomTemperature.Cells.Clear();
					roomTemperature.Cells.AddRange(cells);
				}

				foreach (var cell in cells)
				{
					var index = CellIndicesUtility.CellToIndex(cell, mapSizeX);
					_airCellGrid[index] = true;
					if (isOutdoorRoom)
					{
						_outdoorCellGrid[index] = true;
						_outdoorCellCount++;
					}
					else
					{
						_indoorCellCount++;
					}
				}
			}

			foreach (var key in _roomTemperatures.Where(kv => !kv.Value.IsValid).Select(kv => kv.Key).ToList())
			{
				_roomTemperatures.Remove(key);
			}

			RebuildVentLinks();
			ApplyOutdoorOutdoorVentTransfers();

			foreach (var (cell, energy) in _pushHeatWaitQueue)
			{
				PushHeat(cell, energy);
			}
			_pushHeatWaitQueue.Clear();

			ThermalBuildingUtil.ApplyThermalSources(this);
			
			foreach (var (roomId, temperature) in _roomTemperaturesWaitQueue)
			{
				SetRoomAverageTemperature(roomId, temperature);
			}
			_roomTemperaturesWaitQueue.Clear();
		}

		private void RebuildVentLinks()
		{
			_ventLinks.Clear();
			_roomUnionParent.Clear();
			_outdoorLeakingRoomRoots.Clear();

			_ventBuildings.RemoveWhere(b => b == null || !b.Spawned);

			foreach (var building in _ventBuildings)
			{
				if (!ThermalBuildingUtil.IsVentilationActive(building))
				{
					continue;
				}

				if (!TryBuildVentLink(building, out var link))
				{
					continue;
				}

				_ventLinks.Add(link);

				if (!link.A.IsOutdoor && !link.B.IsOutdoor
				    && link.A.IsValid && link.B.IsValid
				    && link.A.RoomId != link.B.RoomId)
				{
					UnionRooms(link.A.RoomId, link.B.RoomId);
				}
				else if (link.A.IsOutdoor ^ link.B.IsOutdoor)
				{
					var indoorId = link.A.IsOutdoor ? link.B.RoomId : link.A.RoomId;
					if (indoorId >= 0)
					{
						_outdoorLeakingRoomRoots.Add(FindRoot(indoorId));
					}
				}
			}

			// Re-root outdoor leak set after unions so every merged indoor room is covered.
			if (_outdoorLeakingRoomRoots.Count > 0)
			{
				var leaking = _outdoorLeakingRoomRoots.ToList();
				_outdoorLeakingRoomRoots.Clear();
				foreach (var roomId in leaking)
				{
					_outdoorLeakingRoomRoots.Add(FindRoot(roomId));
				}
			}
		}

		private bool TryBuildVentLink(Building building, out VentLink link)
		{
			link = default;
			var map = building.Map;
			if (map == null)
			{
				return false;
			}

			var facing = building.Rotation.FacingCell;
			IntVec3? sideA = null;
			IntVec3? sideB = null;

			foreach (var cell in building.OccupiedRect())
			{
				var a = cell + facing;
				var b = cell - facing;
				if (a.InBounds(map) && a.GetEdifice(map) == null)
				{
					sideA ??= a;
				}

				if (b.InBounds(map) && b.GetEdifice(map) == null)
				{
					sideB ??= b;
				}
			}

			if (!sideA.HasValue || !sideB.HasValue)
			{
				return false;
			}

			link = new VentLink
			{
				Building = building,
				A = ClassifyEndpoint(sideA.Value),
				B = ClassifyEndpoint(sideB.Value),
				Multiplier = Settings.ventExchangeCoeff.Value,
			};
			return link.A.IsValid && link.B.IsValid;
		}

		private VentEndpoint ClassifyEndpoint(IntVec3 cell)
		{
			var room = cell.GetRoom(_map);
			if (room == null)
			{
				return new VentEndpoint
				{
					Cell = cell,
					RoomId = -1,
					IsOutdoor = true,
					IsValid = true,
				};
			}

			var outdoor = room.UsesOutdoorTemperature || room.PsychologicallyOutdoors;
			return new VentEndpoint
			{
				Cell = cell,
				RoomId = outdoor ? -1 : room.ID,
				IsOutdoor = outdoor,
				IsValid = true,
			};
		}

		private int FindRoot(int roomId)
		{
			if (!_roomUnionParent.TryGetValue(roomId, out var parent))
			{
				_roomUnionParent[roomId] = roomId;
				return roomId;
			}

			if (parent == roomId)
			{
				return roomId;
			}

			var root = FindRoot(parent);
			_roomUnionParent[roomId] = root;
			return root;
		}

		private void UnionRooms(int a, int b)
		{
			var rootA = FindRoot(a);
			var rootB = FindRoot(b);
			if (rootA != rootB)
			{
				_roomUnionParent[rootB] = rootA;
			}
		}

		private void ApplyOutdoorOutdoorVentTransfers()
		{
			var temps = CurrentTemperatures;
			var mapSizeX = _map.Size.x;
			var roomCoeff = Settings.roomDiffusivity.Value;

			foreach (var link in _ventLinks)
			{
				if (!link.A.IsOutdoor || !link.B.IsOutdoor)
				{
					continue;
				}

				var indexA = CellIndicesUtility.CellToIndex(link.A.Cell, mapSizeX);
				var indexB = CellIndicesUtility.CellToIndex(link.B.Cell, mapSizeX);
				var tempA = temps[indexA];
				var tempB = temps[indexB];
				var d = tempA - tempB;
				if (Mathf.Abs(d) < 0.0001f)
				{
					continue;
				}

				var rate = Mathf.Clamp01(roomCoeff * Mathf.Max(0f, link.Multiplier));
				var transfer = d * 0.5f * rate;
				temps[indexA] -= transfer;
				temps[indexB] += transfer;
			}
		}

		protected Task AsyncSimulationTick()
		{
			var size = _map.Size;

			var prev = CurrentTemperatures;
			var next = NextTemperatures;
			var outdoorTemperature = EffectiveOutdoorTemperature;
			var baseOutdoorTemperature = _map.mapTemperature.OutdoorTemp;
			var roofGrid = _map.roofGrid;

			_dataLock = true;
			float ventLeakedHeat = 0f;
			{
				Parallel.For(0, _pushHeatGrid.Length,
					i =>
					{
						var heat = _pushHeatGrid[i];
						if (heat == 0f)
						{
							return;
						}

						_pushHeatGrid[i] = 0f;

						if (!_airCellGrid[i])
						{
							heat *= Settings.wallDiffusivity.Value;
						}
						prev[i] += heat;
					});

				Parallel.For(0, prev.Length,
					i =>
					{
						var x = i % size.x;
						var y = i / size.x;

						var temperature = NextCellTemperature(x, y, prev, size, roofGrid, outdoorTemperature);
						next[i] = temperature;
					});

				var roomGroups = BuildVentMergedRoomGroups();
				var ventLeakLock = new object();
				Parallel.ForEach(roomGroups,
					(group) =>
					{
						float sum = 0f;
						var rt = group.Temperature;
						var offset = group.TemperatureOffset;
						var coefficient = Settings.roomDiffusivity.Value;

						if (group.LeakToOutdoor)
						{
							var roomCells = Mathf.Max(1, group.Cells.Count);
							var ventCountFactor = Mathf.Max(1, group.OutdoorVentCount);
							var roomSizeFactor = Mathf.Clamp(ventCountFactor / Mathf.Sqrt(roomCells), 0.05f, 1f);
							var leakRate = Mathf.Clamp01(
								coefficient
								* group.OutdoorLeakMultiplier
								* roomSizeFactor);
							var dT = outdoorTemperature - rt;
							var outdoorStep = dT * leakRate;
							var baseMaxDelta = Mathf.Max(0f, Settings.ventOutdoorMaxDeltaPerTick.Value);
							if (baseMaxDelta > 0f)
							{
								// Heat flow is already proportional to dT. Scale the clamp as well so
								// larger temperature gaps converge faster, using the full sim range.
								var normalizedDiff = Mathf.Clamp01(Mathf.Abs(dT) / (MaxTemperature - MinTemperature));
								var diffFactor = 0.5f + normalizedDiff * 2.5f;
								var maxDelta = baseMaxDelta * diffFactor;
								outdoorStep = Mathf.Clamp(outdoorStep, -maxDelta, maxDelta);
							}

							rt += outdoorStep;
							// Room cooling (outdoorStep < 0) dumps heat outdoors; warming draws from outdoors.
							var transferredHeat = -outdoorStep * group.Cells.Count;
							if (transferredHeat != 0f)
							{
								lock (ventLeakLock)
								{
									ventLeakedHeat += transferredHeat;
								}
							}
						}

						foreach (var cell in group.Cells)
						{
							var cellIndex = CellIndicesUtility.CellToIndex(cell, size.x);
							var temperature = next[cellIndex] + offset;
							if (coefficient > 0f)
							{
								var d = rt - temperature;
								temperature += d * coefficient;
							}

							next[cellIndex] = temperature;
							sum += temperature;
						}

						var cellCount = group.Cells.Count;
						var newRoomAvgTemperature = cellCount > 0 ? sum / cellCount : rt;
						foreach (var roomId in group.MemberRoomIds)
						{
							if (_roomTemperatures.TryGetValue(roomId, out var roomTemperature))
							{
								roomTemperature.Temperature = newRoomAvgTemperature;
								roomTemperature.TemperatureOffset = 0f;
							}
						}
					});

				_currentIndex = (_currentIndex + 1) % 2;
			}

			AbsorbOutdoorCellHeat(ventLeakedHeat);
			_dataLock = false;

			InvalidateRoomTemperatureReadCache();

			var temperatureDrawer = _map.mapTemperature.Drawer as TemperatureCellBoolDrawer;
			if (temperatureDrawer != null)
			{
				temperatureDrawer.MarkTemperatureAsDirty();
			}

			return Task.CompletedTask;
		}

		private sealed class MergedRoomGroup
		{
			public float Temperature;
			public float TemperatureOffset;
			public readonly List<IntVec3> Cells = [];
			public readonly List<int> MemberRoomIds = [];
			public bool LeakToOutdoor;
			public float OutdoorLeakMultiplier = 1f;
			public int OutdoorVentCount = 0;
		}

		private List<MergedRoomGroup> BuildVentMergedRoomGroups()
		{
			var groupsByRoot = new Dictionary<int, MergedRoomGroup>();

			foreach (var (roomId, roomTemperature) in _roomTemperatures)
			{
				if (!roomTemperature.IsValid)
				{
					continue;
				}

				var root = _roomUnionParent.ContainsKey(roomId) ? FindRoot(roomId) : roomId;
				if (!groupsByRoot.TryGetValue(root, out var group))
				{
					group = new MergedRoomGroup
					{
						LeakToOutdoor = _outdoorLeakingRoomRoots.Contains(root),
						OutdoorLeakMultiplier = 1f,
					};
					groupsByRoot.Add(root, group);
				}

				group.MemberRoomIds.Add(roomId);
				group.TemperatureOffset += roomTemperature.TemperatureOffset;

				var weight = roomTemperature.Cells.Count;
				var previousCells = group.Cells.Count;
				if (weight > 0)
				{
					if (previousCells <= 0)
					{
						group.Temperature = roomTemperature.Temperature;
					}
					else
					{
						group.Temperature =
							(group.Temperature * previousCells + roomTemperature.Temperature * weight)
							/ (previousCells + weight);
					}
				}

				group.Cells.AddRange(roomTemperature.Cells);
			}

			// Strongest vent multiplier toward outdoor for leaking groups.
			foreach (var link in _ventLinks)
			{
				if (!(link.A.IsOutdoor ^ link.B.IsOutdoor))
				{
					continue;
				}

				var indoorId = link.A.IsOutdoor ? link.B.RoomId : link.A.RoomId;
				if (indoorId < 0)
				{
					continue;
				}

				var root = FindRoot(indoorId);
				if (groupsByRoot.TryGetValue(root, out var group))
				{
					group.OutdoorLeakMultiplier = Mathf.Max(group.OutdoorLeakMultiplier, link.Multiplier);
					group.OutdoorVentCount++;
				}
			}

			return groupsByRoot.Values.ToList();
		}

		/// <param name="externalHeat">
		/// Heat in cell-degrees dumped into (or drawn from) the outdoor reservoir this tick
		/// (e.g. indoor-outdoor vent leaks). Positive warms the outdoor offset.
		/// </param>
		private void AbsorbOutdoorCellHeat(float externalHeat)
		{
			var effectiveOutdoorTemperature = EffectiveOutdoorTemperature;
			var temperatures = CurrentTemperatures;
			var outdoorAbsorptionRate = Mathf.Clamp01(Settings.outdoorHeatAbsorptionRate.Value);
			var outdoorRecoveryRate = Mathf.Clamp01(Settings.outdoorTemperatureRecoveryRate.Value);
			float absorbedTemperature = externalHeat;

			if (outdoorAbsorptionRate > 0f && _outdoorCellCount > 0)
			{
				for (var i = 0; i < temperatures.Length; i++)
				{
					if (!_outdoorCellGrid[i])
					{
						continue;
					}

					var excess = temperatures[i] - effectiveOutdoorTemperature;
					if (Mathf.Abs(excess) < 0.0001f)
					{
						continue;
					}

					var captured = excess * outdoorAbsorptionRate;
					temperatures[i] -= captured;
					absorbedTemperature += captured;
				}
			}

			var outdoorThermalMass = OutdoorThermalMass;
			_outdoorTemperatureOffset += absorbedTemperature / outdoorThermalMass;

			if (outdoorRecoveryRate > 0f)
			{
				_outdoorTemperatureOffset += (0f - _outdoorTemperatureOffset) * outdoorRecoveryRate;
			}
		}

		private unsafe float NextCellTemperature(int x, int y,
			float[] tempGrid, IntVec3 size, RoofGrid roofGrid, float outdoorTemperature)
		{
			var index = CellToIndex(x, y, size);

			var cellTemperature = tempGrid[index.Value];

			var ventilation = _ventilationGrids[index.Value];

			bool cellIsWall;
			if (ventilation.HasValue)
			{
				cellIsWall = false;
			}
			else
			{
				cellIsWall = !_airCellGrid[index.Value];
			}

			var roofDef = roofGrid.RoofAt(index.Value);

			float roofWeight;
			// Outdoor air returns to the global outdoor reservoir via AbsorbOutdoorCellHeat.
			// Applying sky diffusivity here would discard local heat dumps before they can be absorbed.
			if (_outdoorCellGrid[index.Value])
			{
				roofWeight = 0f;
			}
			else if (roofDef == null)
			{
				roofWeight = Settings.skyDiffusivity.Value;
			}
			else
			{
				roofWeight = roofDef.isThickRoof ? Settings.thickRoofDiffusivity.Value : Settings.roofDiffusivity.Value;
			}

			if (cellIsWall)
			{
				roofWeight = Mathf.Min(roofWeight, Settings.roofDiffusivity.Value);
			}

			var temperatures = stackalloc float[4];
			var weights = stackalloc float[4];
			(temperatures[0], weights[0]) = GetCellInfo(x + 1, y, size, cellIsWall, tempGrid, outdoorTemperature);
			(temperatures[1], weights[1]) = GetCellInfo(x, y + 1, size, cellIsWall, tempGrid, outdoorTemperature);
			(temperatures[2], weights[2]) = GetCellInfo(x - 1, y, size, cellIsWall, tempGrid, outdoorTemperature);
			(temperatures[3], weights[3]) = GetCellInfo(x, y - 1, size, cellIsWall, tempGrid, outdoorTemperature);

			var baseHeatTransferCoefficient = Settings.baseHeatTransferCoefficient.Value;

			var cellEnergy = cellTemperature - outdoorTemperature;
			var cellEnergySign = Mathf.Sign(cellEnergy);
			var cellEnergyValue = Mathf.Abs(cellEnergy);
			for (var c = 1; c < baseHeatTransferCoefficient; c++)
			{
				cellEnergyValue *= cellEnergyValue;
			}
			cellEnergyValue *= cellEnergySign;

			var weightedTarget = 0f;
			var totalWeight = 0f;
			for (var i = 0; i < 4; i++)
			{
				var weight = weights[i];
				var effectiveWeight = weight;

				var targetCellEnergy = temperatures[i] - outdoorTemperature;
				var targetCellEnergySign = Mathf.Sign(targetCellEnergy);
				var targetCellEnergyValue = Mathf.Abs(targetCellEnergy);
				for (var c = 1; c < baseHeatTransferCoefficient; c++)
				{
					targetCellEnergyValue *= targetCellEnergyValue;
					effectiveWeight *= weights[i];
				}
				targetCellEnergyValue *= targetCellEnergySign;

				weightedTarget += targetCellEnergyValue * effectiveWeight;
				totalWeight += effectiveWeight;
			}

			float newValue;
			if (totalWeight > 0f)
			{
				var conductance = totalWeight / 4f;
				var blend = 1f - Mathf.Exp(-ExchangeSharpness * conductance);
				newValue = Mathf.Lerp(cellEnergyValue, weightedTarget / totalWeight, blend);
			}
			else
			{
				newValue = cellEnergyValue;
			}

			var resultSign = Mathf.Sign(newValue);
			newValue = Mathf.Abs(newValue);
			for (var c = 1; c < baseHeatTransferCoefficient; c++)
			{
				newValue = Mathf.Sqrt(newValue);
			}
			
			newValue *= 1f - roofWeight;

			var result = newValue * Mathf.Sign(resultSign) + outdoorTemperature;

			if (result > MaxTemperature)
			{
				result = MaxTemperature;
			}
			else if (result < MinTemperature)
			{
				result = MinTemperature;
			}

			return result;
		}

		private (float temperature, float weight) GetCellInfo(int x, int y, IntVec3 size,
			bool baseCellIsWall,
			float[] tempGrid,
			float defaultTemperature)
		{
			var index = CellToIndex(x, y, size);
			float temperature;
			bool isWall;
			if (!index.HasValue)
			{
				temperature = defaultTemperature;
				isWall = false;
			}
			else
			{
				temperature = tempGrid[index.Value];
				var ventilation = _ventilationGrids[index.Value];
				// 공기 통로가 있는 곳은(벤트, 열린문) 따로 처리
				if (ventilation.HasValue)
				{
					isWall = false;
					if (!baseCellIsWall)
					{
						return (temperature, ventilation.Value);
					}
				}
				else
				{
					isWall = !_airCellGrid[index.Value];
				}
			}

			if (baseCellIsWall == isWall)
			{
				if (baseCellIsWall)
				{
					var wallCoeff = Settings.wallMassDiffusivity.Value;
					if (index.HasValue)
					{
						var wallOverride = _wallThermalCoeffs[index.Value];
						if (wallOverride.HasValue)
						{
							wallCoeff = wallOverride.Value;
						}
					}

					return (temperature, wallCoeff);
				}
				else
				{
					return (temperature, Settings.airDiffusivity.Value);
				}
			}
			else
			{
				var crossCoeff = Settings.wallDiffusivity.Value;
				if (index.HasValue)
				{
					var wallOverride = _wallThermalCoeffs[index.Value];
					if (wallOverride.HasValue)
					{
						crossCoeff = wallOverride.Value;
					}
					else
					{
						var ventilation = _ventilationGrids[index.Value];
						if (ventilation.HasValue)
						{
							crossCoeff = ventilation.Value;
						}
					}
				}

				return (temperature, crossCoeff);
			}
		}

		private int? CellToIndex(int x, int y, IntVec3 size)
		{
			if (x < 0 || y < 0 || x >= size.x || y >= size.z)
			{
				return null;
			}

			return CellIndicesUtility.CellToIndex(x, y, size.x);
		}
	}
}
