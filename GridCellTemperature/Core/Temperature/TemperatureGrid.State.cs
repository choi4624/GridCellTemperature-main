using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using GridCellTemperature.Defs;
using UnityEngine;
using Verse;

namespace GridCellTemperature.Core
{
	// [EN] Holds all per-map state: backing arrays, caches, nested data types, the constructor,
	// and simple derived properties. No simulation logic lives here; other partials read/write
	// these fields. Constructed and mutated on the main thread; simulation partials access the
	// arrays from worker threads while _dataLock guards queued mutations.
	// [KR] 맵별 상태(배열, 캐시, 중첩 타입, 생성자, 파생 속성)를 보관합니다. 시뮬레이션 로직은 없으며
	// 다른 partial 파일들이 이 필드들을 읽고 씁니다. 생성/변경은 메인 스레드에서 이루어지고,
	// 워커 스레드는 배열을 직접 읽으며 _dataLock이 대기 큐 변경을 보호합니다.
	public partial class TemperatureGrid : IExposable
	{
		public static readonly ConcurrentDictionary<int, TemperatureGrid> temperatureGrids = new();

		internal static int MainThreadId = -1;

		private readonly object _roomTempLock = new();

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

		// [EN] Heat sent straight to the outdoor reservoir (e.g. vented cooler exhaust). Written on
		// the main thread, drained by AsyncSimulationTick under this lock.
		// [KR] 실외 저장소로 바로 보내는 열(예: 지붕 있는 냉방기의 배기 열)입니다. 메인 스레드에서
		// 쌓이고, AsyncSimulationTick이 이 잠금 아래에서 비웁니다.
		private readonly object _outdoorHeatLock = new();
		private float _pendingOutdoorHeat = 0f;

		private int _currentIndex = 0;

		private float[] _publishedTemperatures;

		private readonly int _mapSizeX;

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

		private readonly Dictionary<int, RoomTemperature> _roomTemperatures = [];

		private readonly Queue<(int roomId, float temperature)> _roomTemperaturesWaitQueue = [];

		private readonly Dictionary<int, float> _roomTempReadCache = [];

		private int _roomTempReadCacheTick = -1;

		private readonly Dictionary<int, ThermalApplyStamp> _thermalApplyStamps = [];

		private struct ThermalApplyStamp
		{
			public bool Participates;
			public ThermalBuildingRole Role;
			public float Coeff;
			public byte State;
			public int X;
			public int Z;
			public byte Rot;

			public bool Same(ThermalApplyStamp other) =>
				Participates == other.Participates
				&& Role == other.Role
				&& State == other.State
				&& X == other.X
				&& Z == other.Z
				&& Rot == other.Rot
				&& Coeff == other.Coeff;
		}

		private const float MaxTemperature = 1000f;
		private const float MinTemperature = -273.15f;

		private bool _resetTemperatureFlag = false;

		private string _cachedOriginTemperatureString;

		private float _cachedCellTemperatureStringForTemperature;
		private string _cachedCellTemperatureString;

		private string _cachedFinalTemperatureString;

		private readonly int _floor;
		private float _outdoorTemperatureOffset = 0f;
		private int _indoorCellCount = 0;
		private int _outdoorCellCount = 0;
		private int _overlayRoomCells = -1;

		/// <summary>
		/// Cells that participate in diffusion: room air/outdoor plus a 1-cell wall shell.
		/// Void cells on sparse upper floors are excluded from the async loop.
		/// 확산에 참여하는 칸: 방 공기·실외 + 벽 1칸 껍질. 위층 보이드는 비동기 루프에서 제외합니다.
		/// </summary>
		private int[] _activeCellIndices = System.Array.Empty<int>();
		private bool[] _activeCellMark;
		private int _activeCellCount = 0;

		private static bool _isRunningSimulation = false;
		private static float _tickStart = 0f;
		private static float _tickTime = 0f;

		public Map Map
		{
			get { return _map; }
		}

		private float[] CurrentTemperatures
		{
			[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
			get => _publishedTemperatures;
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
		public TemperatureGrid(Map map) : this(map, 0, true)
		{
		}

		private TemperatureGrid(Map map, int floor, bool registerPrimary)
		{
			if (MainThreadId < 0)
			{
				MainThreadId = Thread.CurrentThread.ManagedThreadId;
			}

			this._map = map;
			_floor = floor;
			_mapSizeX = map.cellIndices.SizeX;
			var num = map.cellIndices.NumGridCells;
			_temperatures1 = new float[num];
			_temperatures2 = new float[num];
			_publishedTemperatures = _temperatures1;
			_airCellGrid = new bool[num];
			_outdoorCellGrid = new bool[num];
			_ventilationGrids = new float?[num];
			_wallThermalCoeffs = new float?[num];
			_pushHeatGrid = new float[num];

			if (registerPrimary)
			{
				temperatureGrids[map.uniqueID] = this;
				GridCellTemperature.Access.SteadyEnvironmentEffects_DoCellSteadyEffects.ForgetMap(map.uniqueID);
				_resetTemperatureFlag = true;
			}
			else
			{
				floorTemperatureGrids[FloorKey(map.uniqueID, floor)] = this;
			}
		}

		public static TemperatureGrid GetTemperatureGrid(Map map)
		{
			if (map == null || !temperatureGrids.TryGetValue(map.uniqueID, out var primary))
			{
				return null;
			}

			// No Logical Floors, or this map is still ground only: the original one-grid lookup.
			// Logical Floors가 없거나 이 맵이 아직 지상뿐이면 기존 단일 그리드를 그대로 반환합니다.
			if (!LogicalFloorsBridge.UsePerFloorTemperature(map))
			{
				return primary;
			}

			// The overlay must follow the floor on screen. A leftover floor scope would
			// otherwise paint another floor's heat, so cold and hot show up on the wrong cells.
			// 오버레이는 화면에 보이는 층을 따라야 합니다. 남아 있는 층 스코프를 쓰면
			// 다른 층의 열이 칠해져서 냉온이 엉뚱한 칸에 나타납니다.
			var floor = LogicalFloorsBridge.SampleViewFloor
				? LogicalFloorsBridge.ViewFloor(map)
				: LogicalFloorsBridge.ResolveFloor(map);
			return floor == 0 ? primary : GetOrCreateFloor(map, floor);
		}

		public float BaseOutdoorTemperature => _map.mapTemperature.OutdoorTemp;

		/// <summary>
		/// The outdoor reservoir is one per map. Upper floors share the ground grid's offset and
		/// its thermal mass, so an upper floor with no open-air cells still has a real sink.
		/// 실외 저장소는 맵마다 하나입니다. 위층은 지상 그리드의 오프셋과 열용량을 함께 씁니다.
		/// 실외 칸이 없는 위층도 실제 싱크를 갖게 하기 위해서입니다.
		/// </summary>
		private TemperatureGrid OutdoorHost =>
			_floor != 0 && temperatureGrids.TryGetValue(_map.uniqueID, out var primary) && primary != null
				? primary
				: this;

		public float OutdoorTemperatureOffset => OutdoorHost._outdoorTemperatureOffset;

		public float EffectiveOutdoorTemperature => BaseOutdoorTemperature + OutdoorHost._outdoorTemperatureOffset;

		public float OutdoorThermalMass =>
			Mathf.Max(1f, SharedOutdoorCellCount * Settings.outdoorHeatCapacityPerCell.Value);

		/// <summary>
		/// Open-air cells across every floor of this map. The shared reservoir is sized by all of them.
		/// 이 맵의 모든 층에 있는 실외 칸 수입니다. 공유 저장소 크기는 이 전체 수로 정합니다.
		/// </summary>
		private int SharedOutdoorCellCount
		{
			get
			{
				if (!LogicalFloorsBridge.UsePerFloorTemperature(_map))
				{
					return _outdoorCellCount;
				}

				var total = 0;
				foreach (var pair in floorTemperatureGrids)
				{
					if ((int)(pair.Key >> 32) == _map.uniqueID)
					{
						total += pair.Value._outdoorCellCount;
					}
				}

				var primary = temperatureGrids.TryGetValue(_map.uniqueID, out var p) ? p : null;
				if (primary != null)
				{
					total += primary._outdoorCellCount;
				}

				return total;
			}
		}

		public int OutdoorCellCount => _outdoorCellCount;

		public int IndoorCellCount => _indoorCellCount;

		/// <summary>
		/// Returns true when the building's resolved thermal state differs from the last apply.
		/// The 600-tick refresh uses this to skip cell rewrites.
		/// </summary>
		internal bool MarkAppliedThermalState(Building building, bool participates, ResolvedThermalProfile profile, byte state)
		{
			var stamp = new ThermalApplyStamp
			{
				Participates = participates,
				Role = participates ? profile.Role : default,
				Coeff = participates ? profile.ThermalExchangeCoeff : 0f,
				State = state,
				X = building.Position.x,
				Z = building.Position.z,
				Rot = (byte)building.Rotation.AsInt,
			};

			var id = building.thingIDNumber;
			if (_thermalApplyStamps.TryGetValue(id, out var previous) && previous.Same(stamp))
			{
				return false;
			}

			_thermalApplyStamps[id] = stamp;
			return true;
		}

		internal void ForgetAppliedThermalState(Building building)
		{
			if (building != null)
			{
				_thermalApplyStamps.Remove(building.thingIDNumber);
			}
		}
	}
}
