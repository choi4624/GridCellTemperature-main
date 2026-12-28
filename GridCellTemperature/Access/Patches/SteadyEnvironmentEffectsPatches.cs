// Harmony patch for RimWorld.SteadyEnvironmentEffects.DoCellSteadyEffects. Rewires the melt/snow
// inputs and the "is this cell outdoor-exposed" branch to consult the mod's TemperatureGrid,
// while leaving all SnowGrid, fire, weather and random rolls untouched so other mods (notably
// YetAnotherOptimizer) can still transpile the same method safely.
//
// RimWorld.SteadyEnvironmentEffects.DoCellSteadyEffects에 대한 Harmony 패치입니다. 녹는 양/강설량
// 입력과 "이 셀이 야외 노출인지" 판단 분기를 모드의 TemperatureGrid를 참조하도록 다시 연결하되,
// SnowGrid·불·날씨·랜덤 처리는 그대로 두어 다른 모드(특히 YetAnotherOptimizer)가 같은 메서드를
// 안전하게 함께 트랜스파일할 수 있도록 합니다.

using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using GridCellTemperature.Core;
using HarmonyLib;
using RimWorld;
using Verse;

namespace GridCellTemperature.Access
{
	/// <summary>
	/// EN: Changes only the temperature inputs and the partial-roof branch in vanilla steady
	/// effects. All SnowGrid, fire, weather and random operations remain in the original method so
	/// YaOpt (YetAnotherOptimizer) can apply its delayed/thread-safe transpiler to those operations.
	/// <c>[HarmonyBefore("YetAnotherOptimizer")]</c> is required here: this transpiler must run and
	/// finish its IL pattern-matching before YaOpt's transpiler touches the method, otherwise YaOpt
	/// may see IL shapes it does not expect (or this patch may fail to find its anchors in code
	/// YaOpt has already rewritten). Do not remove or reorder this attribute.
	/// KO: 바닐라 steady effects에서 온도 입력값과 지붕 일부(partial-roof) 분기만 변경합니다.
	/// SnowGrid·불·날씨·랜덤 처리는 원본 메서드에 그대로 남겨두어, YaOpt(YetAnotherOptimizer)가
	/// 해당 연산들에 자신의 지연/스레드 안전 트랜스파일러를 적용할 수 있도록 합니다.
	/// <c>[HarmonyBefore("YetAnotherOptimizer")]</c>는 필수입니다: 이 트랜스파일러가 IL 패턴
	/// 매칭을 마친 뒤에야 YaOpt의 트랜스파일러가 같은 메서드를 건드려야 합니다. 순서가 바뀌면
	/// YaOpt가 예상치 못한 IL 형태를 보게 되거나, 이 패치가 YaOpt에 의해 이미 재작성된 코드에서
	/// 앵커를 찾지 못해 실패할 수 있습니다. 이 속성은 제거하거나 순서를 바꾸면 안 됩니다.
	/// </summary>
	[HarmonyPatch(typeof(SteadyEnvironmentEffects), "DoCellSteadyEffects")]
	[HarmonyBefore("YetAnotherOptimizer")]
	public static class SteadyEnvironmentEffects_DoCellSteadyEffects
	{
		private static readonly FieldInfo OutdoorMeltAmountField =
			AccessTools.Field(typeof(SteadyEnvironmentEffects), "outdoorMeltAmount");

		private static readonly FieldInfo SnowRateField =
			AccessTools.Field(typeof(SteadyEnvironmentEffects), "snowRate");

		private static readonly AccessTools.FieldRef<SteadyEnvironmentEffects, Map> MapFieldRef =
			AccessTools.FieldRefAccess<SteadyEnvironmentEffects, Map>("map");

		private static readonly AccessTools.FieldRef<SteadyEnvironmentEffects, float> SnowRateFieldRef =
			AccessTools.FieldRefAccess<SteadyEnvironmentEffects, float>("snowRate");

		private static readonly MethodInfo RoomTemperatureGetter =
			AccessTools.PropertyGetter(typeof(Room), nameof(Room.Temperature));

		private static readonly MethodInfo CellOutdoorMeltAmountMethod =
			AccessTools.Method(typeof(SteadyEnvironmentEffects_DoCellSteadyEffects), nameof(CellOutdoorMeltAmount));

		private static readonly MethodInfo CellTemperatureMethod =
			AccessTools.Method(typeof(SteadyEnvironmentEffects_DoCellSteadyEffects), nameof(CellTemperature));

		private static readonly MethodInfo CellSnowRateMethod =
			AccessTools.Method(typeof(SteadyEnvironmentEffects_DoCellSteadyEffects), nameof(CellSnowRate));

		private static readonly AccessTools.FieldRef<Room, List<District>> RoomDistricts =
			AccessTools.FieldRefAccess<Room, List<District>>("districts");

		private static readonly AccessTools.FieldRef<ThingGrid, List<Thing>[]> ThingLists =
			AccessTools.FieldRefAccess<ThingGrid, List<Thing>[]>("thingGrid");

		// The first vanilla lookup of each DoCellSteadyEffects call selects the stored state.
		private static EnvironmentCellGrid current;
		private static EnvironmentCellGrid lastEnvironment;
		private static int currentIndex;
		private static IntVec3 currentCell;
		private static EnvironmentCellState currentState;
		private static bool currentValid;

		// Fallback when the vanilla lookup calls cannot be redirected safely.
		private static int cachedMapId = int.MinValue;
		private static int cachedCellIndex = -1;
		private static bool cachedIsIndoor;
		private static bool cachedTemperatureValid;
		private static float cachedTemperature;

		private static void ResetCall()
		{
			current = null;
			currentValid = false;
			currentState = default;
			cachedMapId = int.MinValue;
		}

		internal static void ForgetMap(int mapId)
		{
			if (current != null && current.Map.uniqueID == mapId)
			{
				ResetCall();
			}

			if (lastEnvironment != null && lastEnvironment.Map.uniqueID == mapId)
			{
				lastEnvironment = null;
			}

			if (cachedMapId == mapId)
			{
				cachedMapId = int.MinValue;
			}
		}

		/// <summary>
		/// EN: This is a raw IL transpiler and is inherently fragile. It locates its splice points
		/// by counting expected field loads/property calls (outdoorMeltAmount, snowRate,
		/// Room.Temperature) and by scanning for a specific Or/Ceq/branch shape that marks the
		/// vanilla "room == null || room.UsesOutdoorTemperature" check. If a game update changes
		/// the method's IL shape, the counts/pattern won't match and the code safely bails out
		/// (logging via <see cref="Mod.Warning"/>) and returns the unmodified instructions instead
		/// of applying a wrong patch.
		/// KO: 이 코드는 원시 IL 트랜스파일러이므로 본질적으로 깨지기 쉽습니다. 예상되는 필드
		/// 로드/속성 호출 개수(outdoorMeltAmount, snowRate, Room.Temperature)를 세고, 바닐라의
		/// "room == null || room.UsesOutdoorTemperature" 체크를 나타내는 특정 Or/Ceq/분기 패턴을
		/// 찾아 삽입 위치를 결정합니다. 게임 업데이트로 메서드의 IL 형태가 바뀌면 개수/패턴이
		/// 일치하지 않게 되고, 이 경우 잘못된 패치를 적용하는 대신 <see cref="Mod.Warning"/>으로
		/// 로그를 남기고 안전하게 원본 명령어를 그대로 반환합니다.
		/// </summary>
		public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
		{
			var codes = instructions.ToList();
			var outdoorMeltLoads = codes.Count(code => code.LoadsField(OutdoorMeltAmountField));
			var snowRateLoads = codes.Count(code => code.LoadsField(SnowRateField));
			var roomTemperatureLoads = codes.Count(code => code.Calls(RoomTemperatureGetter));
			var outdoorBranchIndex = FindOutdoorBranchOr(codes);

			if (outdoorMeltLoads != 2 || snowRateLoads != 1
			    || roomTemperatureLoads != 1 || outdoorBranchIndex < 0)
			{
				Mod.Warning(
					$"Could not patch SteadyEnvironmentEffects safely: " +
					$"outdoorMeltLoads={outdoorMeltLoads}, snowRateLoads={snowRateLoads}, " +
					$"roomTemperatureLoads={roomTemperatureLoads}, " +
					$"outdoorBranch={(outdoorBranchIndex >= 0 ? "found" : "missing")}.");
				return codes;
			}

			var replacements = BuildEnvironmentReplacements(codes);
			var result = new List<CodeInstruction>(codes.Count + 9);
			for (var i = 0; i < codes.Count; i++)
			{
				var code = codes[i];

				if (code.LoadsField(OutdoorMeltAmountField))
				{
					// Existing ldarg.0 leaves the SteadyEnvironmentEffects instance on the stack.
					result.Add(new CodeInstruction(code) { opcode = OpCodes.Ldarg_1, operand = null });
					result.Add(new CodeInstruction(OpCodes.Call, CellOutdoorMeltAmountMethod));
					continue;
				}

				if (code.LoadsField(SnowRateField))
				{
					// Keep vanilla snow handling, but suppress snowfall on a warm partial-roof cell.
					result.Add(new CodeInstruction(code) { opcode = OpCodes.Ldarg_1, operand = null });
					result.Add(new CodeInstruction(OpCodes.Call, CellSnowRateMethod));
					continue;
				}

				if (code.Calls(RoomTemperatureGetter))
				{
					// Existing ldloc.0 leaves Room on the stack; append the current cell.
					result.Add(new CodeInstruction(code) { opcode = OpCodes.Ldarg_1, operand = null });
					result.Add(new CodeInstruction(OpCodes.Call, CellTemperatureMethod));
					continue;
				}

				if (replacements != null
				    && (code.opcode == OpCodes.Call || code.opcode == OpCodes.Callvirt)
				    && code.operand is MethodInfo method
				    && replacements.TryGetValue(method, out var replacement))
				{
					result.Add(new CodeInstruction(code) { opcode = OpCodes.Call, operand = replacement });
					continue;
				}

				result.Add(code);
				if (i == outdoorBranchIndex)
				{
					// Vanilla: room == null || room.UsesOutdoorTemperature
					// Grid mod: also treat an unroofed cell as weather-exposed, even if its Room is indoor.
					result.Add(new CodeInstruction(OpCodes.Ldloc_1));
					result.Add(new CodeInstruction(OpCodes.Ldc_I4_0));
					result.Add(new CodeInstruction(OpCodes.Ceq));
					result.Add(new CodeInstruction(OpCodes.Or));
				}
			}

			if (replacements == null)
			{
				Mod.Warning("Could not redirect vanilla environment lookups; using temperature-only patch.");
				var reset = new CodeInstruction(
					OpCodes.Call,
					AccessTools.Method(typeof(SteadyEnvironmentEffects_DoCellSteadyEffects), nameof(ResetCall)));
				reset.labels.AddRange(result[0].labels);
				result[0].labels.Clear();
				reset.blocks.AddRange(result[0].blocks.Where(block => block.blockType == ExceptionBlockType.BeginExceptionBlock));
				result[0].blocks.RemoveAll(block => block.blockType == ExceptionBlockType.BeginExceptionBlock);
				result.Insert(0, reset);
			}

			return result;
		}

		private static Dictionary<MethodInfo, MethodInfo> BuildEnvironmentReplacements(List<CodeInstruction> codes)
		{
			var cellMap = new[] { typeof(IntVec3), typeof(Map) };
			var anchors = new (MethodInfo Original, string Replacement, int Count)[]
			{
				(AccessTools.Method(typeof(GridsUtility), nameof(GridsUtility.GetRoom), cellMap), nameof(ReadRoom), 1),
				(AccessTools.Method(typeof(RoofGrid), nameof(RoofGrid.Roofed), new[] { typeof(IntVec3) }), nameof(ReadRoofed), 1),
				(AccessTools.Method(typeof(GridsUtility), nameof(GridsUtility.GetTerrain), cellMap), nameof(ReadTerrain), 1),
				(AccessTools.Method(typeof(TerrainGrid), nameof(TerrainGrid.TerrainAt), new[] { typeof(IntVec3) }), nameof(ReadTerrainAt), 2),
				(AccessTools.PropertyGetter(typeof(Room), nameof(Room.UsesOutdoorTemperature)), nameof(ReadUsesOutdoorTemperature), 1),
				(AccessTools.Method(typeof(GridsUtility), nameof(GridsUtility.GetThingList), cellMap), nameof(ReadThingList), 1)
			};

			var replacements = new Dictionary<MethodInfo, MethodInfo>();
			foreach (var anchor in anchors)
			{
				if (anchor.Original == null || codes.Count(code => code.Calls(anchor.Original)) != anchor.Count)
				{
					return null;
				}

				replacements.Add(
					anchor.Original,
					AccessTools.Method(typeof(SteadyEnvironmentEffects_DoCellSteadyEffects), anchor.Replacement));
			}

			// The room lookup initializes the state used by every later lookup.
			var firstCall = codes.FirstOrDefault(code => code.opcode == OpCodes.Call || code.opcode == OpCodes.Callvirt);
			if (firstCall == null || !Equals(firstCall.operand, anchors[0].Original))
			{
				return null;
			}

			return replacements;
		}

		private static int FindOutdoorBranchOr(IReadOnlyList<CodeInstruction> codes)
		{
			for (var i = 4; i < codes.Count - 1; i++)
			{
				if (codes[i].opcode == OpCodes.Or
				    && codes[i - 1].opcode == OpCodes.Ldloc_3
				    && codes[i - 2].opcode == OpCodes.Ceq
				    && codes[i + 1].opcode.FlowControl == FlowControl.Cond_Branch)
				{
					return i;
				}
			}

			return -1;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static bool IsCurrentCell(IntVec3 cell) =>
			currentCell.x == cell.x && currentCell.z == cell.z;

		private static Room ReadRoom(IntVec3 cell, Map map)
		{
			cachedMapId = int.MinValue;
			var env = lastEnvironment;
			var perFloor = LogicalFloorsBridge.UsePerFloorTemperature(map);
			if (env == null || perFloor || !ReferenceEquals(env.Map, map) || env.Temperature.Floor != 0)
			{
				var grid = TemperatureGrid.GetTemperatureGrid(map);
				if (grid == null)
				{
					ResetCall();
					return cell.GetRoom(map);
				}

				env = grid.Environment;
				lastEnvironment = env;
			}

			if (env.Contains(cell))
			{
				current = env;
				currentCell = cell;
				var index = cell.z * env.SizeX + cell.x;
				currentIndex = index;
				var room = env.Prepare(cell, index, perFloor);
				currentState = env.Cells[index];
				currentValid = env.IsValid(index);
				return room;
			}

			ResetCall();
			return cell.GetRoom(map);
		}

		private static bool ReadRoofed(RoofGrid roof, IntVec3 cell)
		{
			if (currentValid)
			{
				return (currentState.Flags & EnvironmentCellFlags.Roofed) != 0;
			}

			return roof.Roofed(cell);
		}

		private static TerrainDef ReadTerrain(IntVec3 cell, Map map)
		{
			if (currentValid)
			{
				return currentState.Terrain;
			}

			return cell.GetTerrain(map);
		}

		private static TerrainDef ReadTerrainAt(TerrainGrid terrain, IntVec3 cell)
		{
			var env = current;
			if (currentValid && env.IsValid(currentIndex))
			{
				return currentState.Terrain;
			}

			return terrain.TerrainAt(cell);
		}

		private static bool ReadUsesOutdoorTemperature(Room room)
		{
			if (currentValid && ReferenceEquals(currentState.Room, room))
			{
				return (currentState.Flags & EnvironmentCellFlags.OutdoorRoom) != 0;
			}

			return room.UsesOutdoorTemperature;
		}

		private static List<Thing> ReadThingList(IntVec3 cell, Map map)
		{
			var env = current;
			if (env != null)
			{
				return ThingLists(map.thingGrid)[currentIndex];
			}

			return cell.GetThingList(map);
		}

		private static bool IsIndoorRoom(Map map, IntVec3 cell)
		{
			int mapId = map.uniqueID;
			int index = CellIndicesUtility.CellToIndex(cell, map.Size.x);
			if (cachedMapId != mapId || cachedCellIndex != index)
			{
				cachedMapId = mapId;
				cachedCellIndex = index;
				cachedTemperatureValid = false;
				Room room = cell.GetRoom(map);
				cachedIsIndoor = room != null && !room.UsesOutdoorTemperature;
			}

			return cachedIsIndoor;
		}

		private static float CachedCellTemperature(Map map, IntVec3 cell)
		{
			IsIndoorRoom(map, cell);
			if (!cachedTemperatureValid)
			{
				cachedTemperature = TemperatureGrid.GetTemperature(map, cell);
				cachedTemperatureValid = true;
			}

			return cachedTemperature;
		}

		private static float CellOutdoorMeltAmount(SteadyEnvironmentEffects instance, IntVec3 cell)
		{
			var env = current;
			if (currentValid && env.IsValid(currentIndex))
			{
				// The expanded branch lets weather reach partial-roof indoor cells. Their melt is handled
				// once by the original indoor block below, so suppress the outdoor melt copy here.
				if (currentState.IsIndoor)
				{
					return 0f;
				}

				return MeltAmountAt(env.Temperature.PublishedTemperatures[currentIndex]);
			}

			var map = MapFieldRef(instance);
			if (IsIndoorRoom(map, cell))
			{
				return 0f;
			}

			return MeltAmountAt(CachedCellTemperature(map, cell));
		}

		private static float CellSnowRate(SteadyEnvironmentEffects instance, IntVec3 cell)
		{
			var env = current;
			if (currentValid && env.IsValid(currentIndex))
			{
				if (currentState.IsIndoor && env.Temperature.PublishedTemperatures[currentIndex] > 0f)
				{
					return 0f;
				}

				return SnowRateFieldRef(instance);
			}

			var map = MapFieldRef(instance);
			if (IsIndoorRoom(map, cell) && CachedCellTemperature(map, cell) > 0f)
			{
				return 0f;
			}

			return SnowRateFieldRef(instance);
		}

		private static float CellTemperature(Room room, IntVec3 cell)
		{
			var env = current;
			if (env != null && room != null && IsCurrentCell(cell))
			{
				return RoomDistricts(room).Count == 0
					? 21f
					: env.Temperature.PublishedTemperatures[currentIndex];
			}

			var map = room?.Map;
			return map == null ? 21f : TemperatureGrid.GetTemperature(map, cell);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static float MeltAmountAt(float temperature)
		{
			if (temperature < 0f)
			{
				return 0f;
			}

			return temperature < 10f
				? temperature * temperature * 0.0058f * 0.1f
				: temperature * 0.0058f;
		}
	}
}
