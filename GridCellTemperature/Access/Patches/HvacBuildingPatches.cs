// Harmony patches that replace Building_Cooler.TickRare and Building_Heater.TickRare entirely,
// pushing heat/cold into the mod's TemperatureGrid instead of vanilla's room-based temperature
// system, while preserving vanilla power-consumption and "operating at high power" semantics.
//
// Building_Cooler.TickRare와 Building_Heater.TickRare를 완전히 대체하는 Harmony 패치입니다.
// 바닐라의 방 기반 온도 시스템 대신 모드의 TemperatureGrid로 열/냉기를 밀어넣으며, 전력 소비량과
// "고전력 작동 중" 여부 등 바닐라의 동작은 그대로 유지합니다.

using GridCellTemperature.Core;
using GridCellTemperature.Defs;
using HarmonyLib;
using RimWorld;
using Verse;

namespace GridCellTemperature.Access
{
	[HarmonyPatch(typeof(Building_Cooler), nameof(Building_Cooler.TickRare))]
	public static class Building_Cooler_TickRare
	{
		/// <summary>
		/// EN: Replace Stuff wide coolers (e.g. Cooler_Over2W, from the "Replace Stuff" mod/DLC
		/// building family) double the North exhaust offset in vanilla TickRare based on the
		/// building's footprint. Our prefix replaces TickRare entirely, so this helper reproduces
		/// that behaviour via <c>def.size</c> instead of relying on vanilla's own calculation.
		/// KO: 넓은 폭의 Replace Stuff 냉각기(예: Cooler_Over2W 등, "Replace Stuff" 계열 건물)는
		/// 바닐라 TickRare에서 건물 크기에 따라 북쪽 배기 오프셋을 두 배로 늘립니다. 이 프리픽스가
		/// TickRare를 완전히 대체하므로, 바닐라 계산에 의존하지 않고 <c>def.size</c>를 이용해
		/// 동일한 동작을 재현합니다.
		/// </summary>
		private static int GetCoolerExhaustCellDistance(ThingDef def)
		{
			var size = def.size;
			return size.x >= 2 || size.z >= 2 ? 2 : 1;
		}

		/// <summary>
		/// EN: True when the exhaust tile has no roof. With Logical Floors the roof is read from the
		/// floor the exhaust tile actually belongs to, not whichever floor is currently on screen.
		/// KO: 배기 칸에 지붕이 없으면 true입니다. Logical Floors에서는 화면에 보이는 층이 아니라
		/// 배기 칸이 실제로 속한 층의 지붕을 읽습니다.
		/// </summary>
		private static bool IsExhaustTileUnroofed(Map map, Building_Cooler cooler, IntVec3 cell)
		{
			if (map == null || !cell.InBounds(map))
			{
				return false;
			}

			if (!LogicalFloorsBridge.UsePerFloorTemperature(map))
			{
				return map.roofGrid.RoofAt(cell) == null;
			}

			var floor = LogicalFloorsBridge.CellFloor(map, LogicalFloorsBridge.FloorOf(cooler), cell);
			using (LogicalFloorsBridge.UseFloorFields(map, floor))
			{
				return map.roofGrid.RoofAt(cell) == null;
			}
		}

		public static bool Prefix(Building_Cooler __instance)
		{
			var compPowerTrader = __instance.compPowerTrader;
			if (!compPowerTrader.PowerOn)
			{
				return false;
			}

			var exhaustDistance = GetCoolerExhaustCellDistance(__instance.def);
			IntVec3 intVec = __instance.Position + IntVec3.South.RotatedBy(__instance.Rotation);
			IntVec3 intVec2 = __instance.Position + IntVec3.North.RotatedBy(__instance.Rotation) * exhaustDistance;

			var map = __instance.Map;
			var flag = false;
			var compTempControl = __instance.compTempControl;
			if (!intVec2.Impassable(map) && !intVec.Impassable(map))
			{
				var room = LogicalFloorsBridge.RoomOnFloor(map, LogicalFloorsBridge.FloorOf(__instance), intVec);
				var cellTemperature = (room == null || room.UsesOutdoorTemperature) ? TemperatureGrid.GetTemperature(map, intVec) : room.Temperature;

				flag = cellTemperature > compTempControl.TargetTemperature;
			}

			if (flag)
			{
				var ext = __instance.def.GetModExtension<ThermalBuildingExtension>();
				var coolPerSecond = ext?.coolingPerSecond > 0f
					? ext.coolingPerSecond
					: -compTempControl.Props.energyPerSecond;
				var exhaustMultiplier = ext?.heatingPerSecond > 0f ? ext.heatingPerSecond / coolPerSecond : 1.25f;
				var energy = coolPerSecond * 4.1666665f;
				var exhaustEnergy = energy * exhaustMultiplier;
				TemperatureGrid.PushHeatFrom(__instance, intVec, -energy);

				// EN: Unroofed exhaust tile: the cooled amount (1.0x) is sent quickly to the outdoor
				// reservoir (the map), and only the remainder (the power work, e.g. 0.25x) warms the
				// tile. Roofed exhaust tile: the full exhaust stays on the tile, as in a sealed space.
				// KO: 지붕이 없는 배기 칸은 냉각량(1.0배)만큼을 실외 저장소(맵)로 빠르게 보내고,
				// 나머지(전력 일, 예: 0.25배)만 칸에 남깁니다. 지붕이 있는 배기 칸은 닫힌 공간처럼
				// 배기 전체를 그 칸이 그대로 받습니다.
				if (IsExhaustTileUnroofed(map, __instance, intVec2))
				{
					var ventedEnergy = energy < exhaustEnergy ? energy : exhaustEnergy;
					TemperatureGrid.PushOutdoorHeatFrom(__instance, intVec2, ventedEnergy);
					TemperatureGrid.PushHeatFrom(__instance, intVec2, exhaustEnergy - ventedEnergy);
				}
				else
				{
					TemperatureGrid.PushHeatFrom(__instance, intVec2, exhaustEnergy);
				}

				compPowerTrader.PowerOutput = 0f - compPowerTrader.Props.PowerConsumption;
			}
			else
			{
				compPowerTrader.PowerOutput = (0f - compPowerTrader.Props.PowerConsumption) * compTempControl.Props.lowPowerConsumptionFactor;
			}

			compTempControl.operatingAtHighPower = flag;

			return false;
		}
	}

	/// <summary>
	/// EN: <c>ext.heatingPerSecond</c> / <c>ext.coolingPerSecond</c> come from a
	/// <see cref="ThermalBuildingExtension"/> def patch. Caution for mods like Dubs Bad Hygiene
	/// (DBH): DBH's own radiators/fans/split A/C/boilers already push heat through their pipe
	/// network and vanilla room temperature. If a def patch also sets a Heating/Cooling role or
	/// heatingPerSecond/coolingPerSecond for a DBH building, this prefix would push that heat into
	/// the grid a second time ("double heat"). See <c>_Mod/Patches/ThermalBuildings/DubsBadHygiene.xml</c>
	/// for the compatibility patch that intentionally avoids adding those fields to DBH buildings.
	/// KO: <c>ext.heatingPerSecond</c> / <c>ext.coolingPerSecond</c> 값은 <see cref="ThermalBuildingExtension"/>
	/// def 패치에서 옵니다. Dubs Bad Hygiene(DBH) 같은 모드는 주의가 필요합니다: DBH의 라디에이터/
	/// 환풍기/스플릿 에어컨/보일러는 이미 자체 파이프 네트워크와 바닐라 방 온도를 통해 열을
	/// 전달합니다. def 패치에서 DBH 건물에도 Heating/Cooling role이나 heatingPerSecond/
	/// coolingPerSecond를 함께 지정하면, 이 prefix가 같은 열을 그리드에 한 번 더("이중 가열")
	/// 밀어넣게 됩니다. DBH 건물에 해당 필드를 일부러 추가하지 않는 호환성 패치는
	/// <c>_Mod/Patches/ThermalBuildings/DubsBadHygiene.xml</c>을 참고하세요.
	/// </summary>
	[HarmonyPatch(typeof(Building_Heater), nameof(Building_Heater.TickRare))]
	public static class Building_Heater_TickRare
	{
		public static bool Prefix(Building_Heater __instance)
		{
			if (!__instance.Spawned || !__instance.compPowerTrader.PowerOn)
			{
				return false;
			}
			
			var compPowerTrader = __instance.compPowerTrader;
			if (compPowerTrader.PowerOn)
			{
				var map = __instance.Map;
				var compTempControl = __instance.compTempControl;

				var ext = __instance.def.GetModExtension<ThermalBuildingExtension>();
				var room = LogicalFloorsBridge.RoomOnFloor(map, LogicalFloorsBridge.FloorOf(__instance), __instance.Position);
				var cellTemperature = (room == null || room.UsesOutdoorTemperature) ? TemperatureGrid.GetTemperature(map, __instance.Position) : room.Temperature;

				float energyPerSecond;
				if (ext?.role == ThermalBuildingRole.Cooling && ext.coolingPerSecond > 0f)
				{
					energyPerSecond = -ext.coolingPerSecond;
				}
				else if (ext?.heatingPerSecond > 0f)
				{
					energyPerSecond = ext.heatingPerSecond;
				}
				else
				{
					energyPerSecond = compTempControl.Props.energyPerSecond;
				}

				// Building_Heater + negative energyPerSecond (e.g. Gravship ColdPump) acts as a cooler.
				var isCoolerMode = energyPerSecond < 0f;
				var shouldOperate = isCoolerMode
					? cellTemperature > compTempControl.TargetTemperature
					: cellTemperature < compTempControl.TargetTemperature;

				var energy = energyPerSecond * 4.1666665f;
				CompProperties_Power props = compPowerTrader.Props;
				if (shouldOperate)
				{
					TemperatureGrid.PushHeatFrom(__instance, __instance.Position, energy);
					compPowerTrader.PowerOutput = 0f - props.PowerConsumption;
				}
				else
				{
					compPowerTrader.PowerOutput = (0f - props.PowerConsumption) * compTempControl.Props.lowPowerConsumptionFactor;
				}
				compTempControl.operatingAtHighPower = shouldOperate;
			}

			return false;
		}
	}
}
