using System;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace GridCellTemperature.Core
{
	/// <summary>
	/// Optional bridge to dd.Logical Floors. When that mod is absent, or the map has no
	/// floor above/below ground, every method reports "not in use" and callers keep the
	/// original single-grid temperature algorithm.
	/// dd.Logical Floors 선택 연동입니다. 모드가 없거나 맵에 지상 외 층이 없으면
	/// "미사용"으로 보고, 호출부는 기존 단일 그리드 온도 계산을 그대로 탑니다.
	/// </summary>
	public static class LogicalFloorsBridge
	{
		private static int _bindState;
		private static bool _logged;

		private static Func<object> _getFrame;
		private static Func<object, Map> _frameMap;
		private static Func<object, int> _effectiveFloor;
		private static Func<Thing, int> _floorOf;
		private static Func<Map, int, IntVec3, int> _cellFloor;
		private static Func<Map, int[]> _floorsOf;
		private static Func<Map, int, IDisposable> _enter;
		private static Func<Map, object> _stateOf;
		private static FieldInfo _viewFloorField;
		private static MethodInfo _manager;

		private static int _useMapId = int.MinValue;
		private static int _useFrame = int.MinValue;
		private static bool _useValue;

		private static int _resMapId = int.MinValue;
		private static object _resFrame;
		private static int _resView = int.MinValue;
		private static int _resFloor;

		public static bool IsModLoaded => Ensure();

		/// <summary>
		/// True only when Logical Floors is loaded and this map actually has another floor.
		/// A ground-only map keeps the original algorithm even if the mod is enabled.
		/// Logical Floors가 켜져 있고 이 맵에 다른 층이 있을 때만 true입니다.
		/// 모드가 켜져 있어도 지상만 있는 맵은 기존 알고리즘을 유지합니다.
		/// </summary>
		public static bool UsePerFloorTemperature(Map map)
		{
			if (map == null || !Ensure())
			{
				return false;
			}

			var frame = UnityEngine.Time.frameCount;
			if (_useMapId == map.uniqueID && _useFrame == frame)
			{
				return _useValue;
			}

			_useMapId = map.uniqueID;
			_useFrame = frame;
			_useValue = false;
			var floors = FloorsOf(map);
			for (var i = 0; i < floors.Length; i++)
			{
				if (floors[i] != 0)
				{
					_useValue = true;
					break;
				}
			}

			if (_useValue && !_logged)
			{
				_logged = true;
				Mod.Log("dd.Logical Floors가 켜져 있어 층 타일이 있는 층마다 온도를 따로 계산합니다.");
			}

			return _useValue;
		}

		/// <summary>
		/// Floor a scoped call is on, otherwise the floor currently being viewed.
		/// 스코프 안이면 그 층, 아니면 지금 보고 있는 층입니다.
		/// </summary>
		public static int ResolveFloor(Map map)
		{
			if (map == null || !Ensure())
			{
				return 0;
			}

			var frame = _getFrame();
			if (frame != null && _frameMap(frame) == map)
			{
				if (_resMapId == map.uniqueID && ReferenceEquals(_resFrame, frame))
				{
					return _resFloor;
				}

				_resMapId = map.uniqueID;
				_resFrame = frame;
				_resView = int.MinValue;
				_resFloor = _effectiveFloor(frame);
				return _resFloor;
			}

			var view = ViewFloor(map);
			if (_resMapId == map.uniqueID && _resFrame == null && _resView == view)
			{
				return _resFloor;
			}

			_resMapId = map.uniqueID;
			_resFrame = null;
			_resView = view;
			_resFloor = view;
			return view;
		}

		public static int FloorOf(Thing thing)
		{
			if (thing == null || !Ensure())
			{
				return 0;
			}

			try
			{
				return _floorOf(thing);
			}
			catch (Exception e)
			{
				Mod.Warning(e.ToString());
				return 0;
			}
		}

		/// <summary>
		/// Floor that actually has a tile at this cell, at or below <paramref name="preferred"/>.
		/// Ground cells always stay on the ground. An upper cell with no floor tile falls
		/// through to the floor that does.
		/// 이 칸에 실제로 바닥 타일이 있는 층입니다. preferred 층부터 아래로 찾습니다.
		/// 지상은 항상 지상이고, 위층 타일이 없는 칸은 타일이 있는 아래층으로 내려갑니다.
		/// </summary>
		public static int CellFloor(Map map, int preferred, IntVec3 cell)
		{
			if (map == null || !Ensure())
			{
				return preferred;
			}

			try
			{
				return _cellFloor(map, preferred, cell);
			}
			catch (Exception e)
			{
				Mod.Warning(e.ToString());
				return preferred;
			}
		}

		public static int[] FloorsOf(Map map)
		{
			if (map == null || !Ensure())
			{
				return new[] { 0 };
			}

			try
			{
				var floors = _floorsOf(map);
				if (floors == null || floors.Length == 0)
				{
					return new[] { 0 };
				}

				return floors;
			}
			catch (Exception e)
			{
				Mod.Warning(e.ToString());
				return new[] { 0 };
			}
		}

		/// <summary>
		/// Points the map's room, roof, thing and building lists at this floor, then restores them.
		/// FloorScope only sets the current floor; it does not replace those fields.
		/// 맵의 방, 지붕, 물건, 건물 목록을 이 층으로 돌렸다가 되돌립니다.
		/// FloorScope는 현재 층만 바꿀 뿐 이 필드를 갈아 끼우지 않습니다.
		/// </summary>
		public static IDisposable UseFloorFields(Map map, int floor)
		{
			if (map == null || !Ensure())
			{
				return EmptyScope.Instance;
			}

			return new FloorFieldScope(map, floor);
		}

		public static IDisposable Enter(Map map, int floor)
		{
			if (map == null || !Ensure())
			{
				return EmptyScope.Instance;
			}

			try
			{
				return _enter(map, floor) ?? EmptyScope.Instance;
			}
			catch (Exception e)
			{
				Mod.Warning(e.ToString());
				return EmptyScope.Instance;
			}
		}

		private static int ViewFloor(Map map)
		{
			var state = _stateOf(map);
			if (state == null)
			{
				return 0;
			}

			return (int)_viewFloorField.GetValue(state);
		}

		private static bool Ensure()
		{
			if (_bindState == 2)
			{
				return true;
			}

			if (_bindState == 1)
			{
				return false;
			}

			try
			{
				Bind();
				_bindState = 2;
				return true;
			}
			catch (Exception e)
			{
				_bindState = 1;
				Mod.Warning("dd.Logical Floors 연동을 건너뜁니다. 기존 온도 계산을 사용합니다. " + e.Message);
				return false;
			}
		}

		private static void Bind()
		{
			var contextType = AccessTools.TypeByName("LogicalFloors.FloorContext");
			var frameType = AccessTools.TypeByName("LogicalFloors.FloorFrame");
			var floorsType = AccessTools.TypeByName("LogicalFloors.Floors");
			var apiType = AccessTools.TypeByName("LogicalFloors.API.FloorApi");
			if (contextType == null || frameType == null || floorsType == null || apiType == null)
			{
				throw new InvalidOperationException("Logical Floors types were not found.");
			}

			var frameGetter = AccessTools.PropertyGetter(contextType, "Frame");
			var effective = AccessTools.PropertyGetter(frameType, "EffectiveFloor");
			var mapField = AccessTools.Field(frameType, "Map");
			var floorOf = AccessTools.Method(floorsType, "Of", new[] { typeof(Thing) });
			var cellFloor = AccessTools.Method(floorsType, "CellFloor", new[] { typeof(Map), typeof(int), typeof(IntVec3) });
			var stateOf = AccessTools.Method(floorsType, "State", new[] { typeof(Map) });
			var getFloors = AccessTools.Method(apiType, "GetFloors", new[] { typeof(Map) });
			var enter = AccessTools.Method(apiType, "EnterFloor", new[] { typeof(Map), typeof(int) });
			var navigation = AccessTools.TypeByName("LogicalFloors.FloorNavigation");
			_manager = navigation == null ? null : AccessTools.Method(navigation, "Manager");
			if (frameGetter == null || effective == null || mapField == null || floorOf == null
			    || cellFloor == null || stateOf == null || getFloors == null || enter == null || _manager == null)
			{
				throw new InvalidOperationException("Logical Floors temperature API was not recognized.");
			}

			var stateType = stateOf.ReturnType;
			_viewFloorField = AccessTools.Field(stateType, "viewFloor");
			if (_viewFloorField == null || _viewFloorField.FieldType != typeof(int))
			{
				throw new InvalidOperationException("Logical Floors view floor field was not recognized.");
			}

			_getFrame = CreateStaticCallAsObject(frameGetter);
			_frameMap = instance => (Map)mapField.GetValue(instance);
			_effectiveFloor = CreateOpenIntCall(effective);
			_floorOf = (Func<Thing, int>)Delegate.CreateDelegate(typeof(Func<Thing, int>), floorOf);
			_cellFloor = (Func<Map, int, IntVec3, int>)Delegate.CreateDelegate(typeof(Func<Map, int, IntVec3, int>), cellFloor);
			_floorsOf = (Func<Map, int[]>)Delegate.CreateDelegate(typeof(Func<Map, int[]>), getFloors);
			_stateOf = CreateMapCallAsObject(stateOf);
			_enter = (Func<Map, int, IDisposable>)Delegate.CreateDelegate(typeof(Func<Map, int, IDisposable>), enter);
		}

		private static Func<Map, object> CreateMapCallAsObject(MethodInfo method)
		{
			var dynamic = new DynamicMethod("GctLf_" + method.Name, typeof(object), new[] { typeof(Map) }, typeof(LogicalFloorsBridge).Module, skipVisibility: true);
			var il = dynamic.GetILGenerator();
			il.Emit(OpCodes.Ldarg_0);
			il.Emit(OpCodes.Call, method);
			il.Emit(OpCodes.Ret);
			return (Func<Map, object>)dynamic.CreateDelegate(typeof(Func<Map, object>));
		}

		private static Func<object> CreateStaticCallAsObject(MethodInfo method)
		{
			var dynamic = new DynamicMethod("GctLf_" + method.Name, typeof(object), Type.EmptyTypes, typeof(LogicalFloorsBridge).Module, skipVisibility: true);
			var il = dynamic.GetILGenerator();
			il.Emit(OpCodes.Call, method);
			il.Emit(OpCodes.Ret);
			return (Func<object>)dynamic.CreateDelegate(typeof(Func<object>));
		}

		private static Func<object, int> CreateOpenIntCall(MethodInfo method)
		{
			var dynamic = new DynamicMethod("GctLf_" + method.Name, typeof(int), new[] { typeof(object) }, typeof(LogicalFloorsBridge).Module, skipVisibility: true);
			var il = dynamic.GetILGenerator();
			il.Emit(OpCodes.Ldarg_0);
			il.Emit(OpCodes.Castclass, method.DeclaringType);
			il.Emit(OpCodes.Call, method);
			il.Emit(OpCodes.Ret);
			return (Func<object, int>)dynamic.CreateDelegate(typeof(Func<object, int>));
		}

		private static object Manager(Map map, int floor, string field, Type componentType)
		{
			return _manager.MakeGenericMethod(componentType).Invoke(null, new object[] { map, floor, field });
		}

		private sealed class FloorFieldScope : IDisposable
		{
			private readonly Map _map;
			private readonly RegionGrid _regions;
			private readonly RoofGrid _roof;
			private readonly ThingGrid _things;
			private readonly ListerThings _lister;

			public FloorFieldScope(Map map, int floor)
			{
				_map = map;
				_regions = Swap(map.regionGrid, Manager(map, floor, "regionGrid", typeof(RegionGrid)) as RegionGrid, value => map.regionGrid = value);
				_roof = Swap(map.roofGrid, Manager(map, floor, "roofGrid", typeof(RoofGrid)) as RoofGrid, value => map.roofGrid = value);
				_things = Swap(map.thingGrid, Manager(map, floor, "thingGrid", typeof(ThingGrid)) as ThingGrid, value => map.thingGrid = value);
				_lister = Swap(map.listerThings, Manager(map, floor, "listerThings", typeof(ListerThings)) as ListerThings, value => map.listerThings = value);
			}

			public void Dispose()
			{
				if (_regions != null)
				{
					_map.regionGrid = _regions;
				}

				if (_roof != null)
				{
					_map.roofGrid = _roof;
				}

				if (_things != null)
				{
					_map.thingGrid = _things;
				}

				if (_lister != null)
				{
					_map.listerThings = _lister;
				}
			}

			private static T Swap<T>(T current, T next, Action<T> assign) where T : class
			{
				if (next == null || ReferenceEquals(current, next))
				{
					return null;
				}

				assign(next);
				return current;
			}
		}

		private sealed class EmptyScope : IDisposable
		{
			public static readonly EmptyScope Instance = new();

			public void Dispose()
			{
			}
		}
	}
}
