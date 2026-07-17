using GridCellTemperature.Core;
using GridCellTemperature.Defs;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using UnityEngine;
using Verse;

namespace GridCellTemperature.Access
{
	[HarmonyPatch(typeof(GenTemperature), "TryGetTemperatureForCell")]
	public static class GenTemperature_TryGetTemperatureForCell
	{
		public static bool Prefix(IntVec3 c, Map map, out float tempResult, ref bool __result)
		{
			tempResult = TemperatureGrid.GetTemperature(map, c);
			__result = true;
			return false;
		}
	}

	[HarmonyPatch(typeof(GenTemperature), nameof(GenTemperature.TryGetDirectAirTemperatureForCell))]
	public static class GenTemperature_TryGetDirectAirTemperatureForCell
	{
		public static bool Prefix(IntVec3 c, Map map, out float temperature, ref bool __result)
		{
			if (!c.InBounds(map))
			{
				temperature = 21f;
				__result = false;
				return false;
			}

			if (c.GetRoom(map) == null)
			{
				temperature = 21f;
				__result = false;
				return false;
			}

			if (TemperatureGrid.GetTemperatureGrid(map) == null)
			{
				temperature = 21f;
				return true;
			}

			temperature = TemperatureGrid.GetTemperature(map, c);
			__result = true;
			return false;
		}
	}

	[HarmonyPatch(typeof(Map), nameof(Map.ConstructComponents))]
	public static class Map_ConstructComponents
	{
		public static void Postfix(Map __instance)
		{
			new TemperatureGrid(__instance);
		}
	}

	[HarmonyPatch(typeof(Map), nameof(Map.ExposeData))]
	public static class Map_ExposeComponents
	{
		public static void Postfix(Map __instance)
		{
			var grid = TemperatureGrid.GetTemperatureGrid(__instance);
			if (grid == null)
			{
				return;
			}

			Scribe_Deep.Look(ref grid, "TemperatureGrid", __instance);
		}
	}

	[HarmonyPatch(typeof(Map), nameof(Map.FinalizeInit))]
	public static class Map_FinalizeInit
	{
		public static void Postfix(Map __instance)
		{
			var grid = TemperatureGrid.GetTemperatureGrid(__instance);
			if (grid == null)
			{
				return;
			}

			grid.OnFinalizeInit();
			ThermalBuildingUtil.RefreshAllBuildings(__instance);
		}
	}

	[HarmonyPatch(typeof(Map), nameof(Map.Dispose))]
	public static class Map_Dispose
	{
		public static void Postfix(Map __instance)
		{
			var grids = TemperatureGrid.temperatureGrids;
			grids.TryRemove(__instance.uniqueID, out _);
		}
	}

	[HarmonyPatch(typeof(World), "WorldTick")]
	public static class World_WorldTick
	{
		public static void Postfix(World __instance)
		{
			if ((Find.TickManager.TicksGame + 17) % 60 == 0)
			{
				TemperatureGrid.RunTemperatureSimulation();
			}
		}
	}

	[HarmonyPatch(typeof(GenTemperature), nameof(GenTemperature.PushHeat), new[] { typeof(IntVec3), typeof(Map), typeof(float) })]
	public static class GenTemperature_PushHeat
	{
		public static bool Prefix(IntVec3 c, Map map, float energy)
		{
			TemperatureGrid.PushHeat(map, c, energy);

			return false;
		}
	}

	[HarmonyPatch(typeof(GlobalControls), "TemperatureString")]
	public static class GlobalControls_TemperatureString
	{
		public static void Postfix(GlobalControls __instance, ref string __result)
		{
			var grid = TemperatureGrid.GetTemperatureGrid(Find.CurrentMap);
			if (grid == null)
			{
				return;
			}

			grid.GetTemperatureString(ref __result);
		}
	}

	/// <summary>
	/// Dev outdoor debug is two lines; expand the temperature label rect so it is not clipped.
	/// </summary>
	[HarmonyPatch(typeof(GlobalControls), nameof(GlobalControls.GlobalControlsOnGUI))]
	public static class GlobalControls_GlobalControlsOnGUI_DevTempLayout
	{
		public static float TemperatureLabelHeight() => Prefs.DevMode ? 48f : 26f;

		public static float TemperatureLabelWidth() => Prefs.DevMode ? 380f : 293f;

		public static float TemperatureLabelXInset() => Prefs.DevMode ? 200f : 100f;

		public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
		{
			var codes = instructions.ToList();
			var temperatureString = AccessTools.Method(typeof(GlobalControls), "TemperatureString");
			var heightGetter = AccessTools.Method(typeof(GlobalControls_GlobalControlsOnGUI_DevTempLayout), nameof(TemperatureLabelHeight));
			var widthGetter = AccessTools.Method(typeof(GlobalControls_GlobalControlsOnGUI_DevTempLayout), nameof(TemperatureLabelWidth));
			var xInsetGetter = AccessTools.Method(typeof(GlobalControls_GlobalControlsOnGUI_DevTempLayout), nameof(TemperatureLabelXInset));
			var rectCtor = AccessTools.Constructor(typeof(UnityEngine.Rect),
				[typeof(float), typeof(float), typeof(float), typeof(float)]);

			for (var i = 0; i < codes.Count; i++)
			{
				if (!codes[i].Calls(temperatureString))
				{
					continue;
				}

				for (var j = i - 1; j >= 0 && j >= i - 20; j--)
				{
					if (codes[j].opcode != OpCodes.Newobj || !Equals(codes[j].operand, rectCtor))
					{
						continue;
					}

					// new Rect(num - xInset, num2 - height, width, height)
					// stack before newobj: ..., x, y, width, height
					if (j >= 1 && IsLdcR4(codes[j - 1], 26f))
					{
						codes[j - 1] = new CodeInstruction(OpCodes.Call, heightGetter);
					}

					if (j >= 2 && IsLdcR4(codes[j - 2], 293f))
					{
						codes[j - 2] = new CodeInstruction(OpCodes.Call, widthGetter);
					}

					if (j >= 4 && IsLdcR4(codes[j - 4], 26f))
					{
						codes[j - 4] = new CodeInstruction(OpCodes.Call, heightGetter);
					}

					if (j >= 7 && IsLdcR4(codes[j - 7], 100f))
					{
						codes[j - 7] = new CodeInstruction(OpCodes.Call, xInsetGetter);
					}

					break;
				}

				for (var j = i + 1; j < codes.Count && j < i + 25; j++)
				{
					if (!IsLdcR4(codes[j], 26f))
					{
						continue;
					}

					codes[j] = new CodeInstruction(OpCodes.Call, heightGetter);
					break;
				}

				break;
			}

			return codes;
		}

		private static bool IsLdcR4(CodeInstruction instruction, float value)
		{
			return instruction.opcode == OpCodes.Ldc_R4
			       && instruction.operand is float f
			       && System.Math.Abs(f - value) < 0.001f;
		}
	}

	[HarmonyPatch(typeof(MapTemperature), nameof(MapTemperature.GetCellBool))]
	public static class MapTemperature_GetCellBool
	{
		private static FieldInfo mapFieldInfo = AccessTools.Field(typeof(MapTemperature), "map");
		public static bool Prefix(MapTemperature __instance, int index, ref bool __result)
		{
			var map = (Map)mapFieldInfo.GetValue(__instance);
			__result = !map.fogGrid.IsFogged(index);
			return false;
		}
	}

	[HarmonyPatch(typeof(MapTemperature), nameof(MapTemperature.MapTemperatureTick))]
	public static class MapTemperature_MapTemperatureTick
	{
		public static bool Prefix(MapTemperature __instance)
		{
			// Room equalize is handled by the grid simulation.
			// Overlay colors refresh via MarkTemperatureAsDirty after simulation.
			// SetDirty (full mesh rebuild) is only needed for topology changes — see Notify_ThingSpawned.
			return false;
		}
	}

	[HarmonyPatch(typeof(MapTemperature), nameof(MapTemperature.Notify_ThingSpawned))]
	public static class MapTemperature_Notify_ThingSpawned
	{
		public static bool Prefix(MapTemperature __instance, Thing thing)
		{
			if (thing.def.AffectsRegions)
			{
				__instance.Drawer.SetDirty();
			}

			return false;
		}
	}

	[HarmonyPatch(typeof(MapTemperature), nameof(MapTemperature.Drawer), MethodType.Getter)]
	public static class MapTemperature_Drawer_Getter
	{
		private static FieldInfo drawerIntField = AccessTools.Field(typeof(MapTemperature), "drawerInt");
		private static FieldInfo mapFieldInfo = AccessTools.Field(typeof(MapTemperature), "map");
		public static bool Prefix(MapTemperature __instance, ref CellBoolDrawer __result)
		{
			var drawerInt = (CellBoolDrawer)drawerIntField.GetValue(__instance);
			if (drawerInt == null)
			{
				var map = (Map)mapFieldInfo.GetValue(__instance);
				drawerInt = new TemperatureCellBoolDrawer(__instance, map.Size.x, map.Size.z, 3600);
				drawerIntField.SetValue(__instance, drawerInt);
			}
			__result = drawerInt;
			return false;
		}
	}

	/// <summary>
	/// Changes only the temperature inputs and the partial-roof branch in vanilla steady effects.
	/// All SnowGrid, fire, weather and random operations remain in the original method so YaOpt can
	/// apply its delayed/thread-safe transpiler to those operations.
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

			var result = new List<CodeInstruction>(codes.Count + 8);
			for (var i = 0; i < codes.Count; i++)
			{
				var code = codes[i];

				if (code.LoadsField(OutdoorMeltAmountField))
				{
					// Existing ldarg.0 leaves the SteadyEnvironmentEffects instance on the stack.
					var loadCell = new CodeInstruction(code)
					{
						opcode = OpCodes.Ldarg_1,
						operand = null
					};
					result.Add(loadCell);
					result.Add(new CodeInstruction(OpCodes.Call, CellOutdoorMeltAmountMethod));
					continue;
				}

				if (code.LoadsField(SnowRateField))
				{
					// Keep vanilla snow handling, but suppress snowfall on a warm partial-roof cell.
					var loadCell = new CodeInstruction(code)
					{
						opcode = OpCodes.Ldarg_1,
						operand = null
					};
					result.Add(loadCell);
					result.Add(new CodeInstruction(OpCodes.Call, CellSnowRateMethod));
					continue;
				}

				if (code.Calls(RoomTemperatureGetter))
				{
					// Existing ldloc.0 leaves Room on the stack; append the current cell.
					var loadCell = new CodeInstruction(code)
					{
						opcode = OpCodes.Ldarg_1,
						operand = null
					};
					result.Add(loadCell);
					result.Add(new CodeInstruction(OpCodes.Call, CellTemperatureMethod));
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

			return result;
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

		private static float CellOutdoorMeltAmount(SteadyEnvironmentEffects instance, IntVec3 cell)
		{
			var map = MapFieldRef(instance);
			var room = cell.GetRoom(map);

			// The expanded branch lets weather reach partial-roof indoor cells. Their melt is handled
			// once by the original indoor block below, so suppress the outdoor melt copy here.
			if (room != null && !room.UsesOutdoorTemperature)
			{
				return 0f;
			}

			return MeltAmountAt(TemperatureGrid.GetTemperature(map, cell));
		}

		private static float CellSnowRate(SteadyEnvironmentEffects instance, IntVec3 cell)
		{
			var map = MapFieldRef(instance);
			var room = cell.GetRoom(map);
			if (room != null && !room.UsesOutdoorTemperature
			    && TemperatureGrid.GetTemperature(map, cell) > 0f)
			{
				return 0f;
			}

			return SnowRateFieldRef(instance);
		}

		private static float CellTemperature(Room room, IntVec3 cell)
		{
			var map = room?.Map;
			return map == null ? 21f : TemperatureGrid.GetTemperature(map, cell);
		}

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

	[HarmonyPatch(typeof(Room), nameof(Room.Temperature), MethodType.Getter)]
	public static class Room_Temperature_Getter
	{
		public static bool Prefix(Room __instance, ref float __result)
		{
			if (__instance.UsesOutdoorTemperature)
			{
				__result = __instance.Map.mapTemperature.OutdoorTemp;
				return false;
			}

			__result = TemperatureGrid.GetRoomAverageTemperature(__instance.Map, __instance.ID);
			return false;
		}
	}

	[HarmonyPatch(typeof(Room), nameof(Room.Temperature), MethodType.Setter)]
	public static class Room_Temperature_Setter
	{
		public static bool Prefix(Room __instance, float value)
		{
			var grid = TemperatureGrid.GetTemperatureGrid(__instance.Map);
			if (grid == null)
			{
				return false;
			}

			grid.SetRoomAverageTemperature(__instance.ID, value);
			return false;
		}
	}

	[HarmonyPatch(typeof(Building_Cooler), nameof(Building_Cooler.TickRare))]
	public static class Building_Cooler_TickRare
	{
		/// <summary>
		/// Replace Stuff wide coolers (e.g. Cooler_Over2W) double the North exhaust offset in vanilla TickRare.
		/// Our prefix replaces TickRare entirely, so match that behaviour via def.size.
		/// </summary>
		private static int GetCoolerExhaustCellDistance(ThingDef def)
		{
			var size = def.size;
			return size.x >= 2 || size.z >= 2 ? 2 : 1;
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
				var room = intVec.GetRoom(map);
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
				var grid = TemperatureGrid.GetTemperatureGrid(map);
				grid.PushHeat(intVec, -energy);
				grid.PushHeat(intVec2, energy * exhaustMultiplier);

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
				var room = __instance.Position.GetRoom(map);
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
					TemperatureGrid.PushHeat(map, __instance.Position, energy);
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

	[HarmonyPatch(typeof(TemperatureVacuumCache), nameof(TemperatureVacuumCache.TryGetAverageCachedRoomTempVacuum))]
	public static class TemperatureCache_TryGetAverageCachedRoomTemp
	{
		public static void Postfix(TemperatureVacuumCache __instance, Room r, ref float temperature, ref float vacuum, ref bool __result)
		{
			temperature = TemperatureGrid.GetRoomAverageTemperature(r.Map, r.ID);
		}
	}

	[HarmonyPatch(typeof(RoomTempTracker), nameof(RoomTempTracker.EqualizeTemperature))]
	public static class RoomTempTracker_EqualizeTemperature
	{
		public static bool Prefix(RoomTempTracker __instance)
		{
			// 타일 기반온도라 필요없는 함수
			// 쓸데없는 로직이 돌지 않게 하기 위해서 기존 로직 빼버린다
			return false;
		}
	}

	[HarmonyPatch(typeof(GenTemperature), nameof(GenTemperature.EqualizeTemperaturesThroughBuilding))]
	public static class GenTemperature_EqualizeTemperaturesThroughBuilding
	{
		public static bool Prefix(Building b, float rate, bool twoWay)
		{
			// 타일 기반온도라 필요없는 함수
			// 쓸데없는 로직이 돌지 않게 하기 위해서 기존 로직 빼버린다
			return false;
		}
	}

	[HarmonyPatch(typeof(Building), nameof(Building.SpawnSetup))]
	public static class Building_SpawnSetup
	{
		public static void Postfix(Building __instance)
		{
			ThermalBuildingUtil.UpdateBuilding(__instance);
			ThermalBuildingUtil.RegisterThermalSource(__instance);
		}
	}

	[HarmonyPatch(typeof(Building), nameof(Building.DeSpawn))]
	public static class Building_DeSpawn
	{
		public static void Prefix(Building __instance, out Map __state)
		{
			__state = __instance.Map;
		}

		public static void Postfix(Building __instance, DestroyMode mode, Map __state)
		{
			ThermalBuildingUtil.UnregisterThermalSource(__instance, __state);
			ThermalBuildingUtil.UnregisterVent(__instance, __state);
		}
	}

	[HarmonyPatch(typeof(ThingWithComps), nameof(ThingWithComps.TickRare))]
	public static class ThingWithComps_TickRare_ThermalBuilding
	{
		public static void Postfix(ThingWithComps __instance)
		{
			if (__instance is not Building building)
			{
				return;
			}

			if (!ThermalBuildingResolver.TryResolveProfile(building, out var profile)
			    || !ThermalBuildingResolver.NeedsPeriodicUpdate(building, profile))
			{
				return;
			}

			ThermalBuildingUtil.UpdateBuilding(building);
		}
	}

	[HarmonyPatch(typeof(Building_Door), "DoorOpen")]
	public static class Building_Door_DoorOpen
	{
		public static void Postfix(Building_Door __instance, int ticksToClose)
		{
			ThermalBuildingUtil.UpdateBuilding(__instance);
		}
	}

	[HarmonyPatch(typeof(Building_Door), "DoorTryClose")]
	public static class Building_Door_DoorTryClose
	{
		public static void Postfix(Building_Door __instance, ref bool __result)
		{
			ThermalBuildingUtil.UpdateBuilding(__instance);
		}
	}

	[HarmonyPatch(typeof(Building_VacBarrier), "ReceiveCompSignal")]
	public static class Building_VacBarrier_ReceiveCompSignal
	{
		public static void Postfix(Building_VacBarrier __instance)
		{
			ThermalBuildingUtil.UpdateBuilding(__instance);
		}
	}

	[HarmonyPatch(typeof(ThingWithComps), nameof(ThingWithComps.GetInspectString))]
	public static class ThingWithComps_GetInspectString_Thermal
	{
		public static void Postfix(ThingWithComps __instance, ref string __result)
		{
			if (__instance is not Building building)
			{
				return;
			}

			var info = ThermalBuildingUtil.GetInspectThermalInfo(building);
			if (info == null)
			{
				return;
			}

			__result = string.IsNullOrEmpty(__result) ? info : __result + "\n" + info;
		}
	}

	[HarmonyPatch(typeof(CellBoolDrawer), nameof(CellBoolDrawer.CellBoolDrawerUpdate))]
	public static class CellBoolDrawer_CellBoolDrawerUpdate
	{
		public static bool Prefix(CellBoolDrawer __instance)
		{
			var temperatureCellBoolDrawer = __instance as TemperatureCellBoolDrawer;
			if (temperatureCellBoolDrawer != null)
			{
				temperatureCellBoolDrawer.TemperatureCellBoolDrawer_CellBoolDrawerUpdate();
			}

			return true;
		}
	}

	[HarmonyPatch(typeof(CellBoolDrawer), nameof(CellBoolDrawer.RegenerateMesh))]
	public static class CellBoolDrawer_RegenerateMesh
	{
		public static bool Prefix(CellBoolDrawer __instance)
		{
			var temperatureCellBoolDrawer = __instance as TemperatureCellBoolDrawer;
			if (temperatureCellBoolDrawer != null)
			{
				temperatureCellBoolDrawer.TemperatureCellBoolDrawer_RegenerateMesh();
				return false;
			}

			return true;
		}
	}
}