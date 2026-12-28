using System;
using GridCellTemperature.Defs;
using RimWorld;
using Verse;

namespace GridCellTemperature.Core
{
	// [EN] Doors that also work as vents (for example [DG]More Door Variants' louver door).
	// While the louvers are open, the door uses the vent room-merging logic whether the door
	// itself is open or closed, so opening and closing the door does not switch heat paths.
	// While the louvers are closed, the door keeps normal open/closed door exchange.
	// [KR] 환풍 기능을 겸하는 문(예: [DG]More Door Variants의 루버 문)을 처리합니다.
	// 루버가 열려 있으면 문 자체가 열려 있든 닫혀 있든 환풍구의 방 통합 로직을 사용해서,
	// 문이 열리고 닫힐 때 열 전달 경로가 바뀌지 않게 합니다.
	// 루버가 닫혀 있으면 일반 문의 열림/닫힘 열교환을 유지합니다.
	public static partial class ThermalBuildingResolver
	{
		private const string VentOpenCloseCommandKey = "CommandDesignateOpenCloseVentLabel";

		/// <summary>
		/// True for a door that has a flickable ventilation control.
		/// </summary>
		public static bool IsVentilatingDoor(Building building)
		{
			if (building is not Building_Door || building.def == null)
			{
				return false;
			}

			var ext = building.def.GetModExtension<ThermalBuildingExtension>();
			if (ext?.doorVentilation == true)
			{
				return true;
			}

			if (building.def.defName == "MDV_LouverDoor"
			    || building.def.thingClass?.Name == "Building_LouverDoor")
			{
				return true;
			}

			var comps = building.def.comps;
			if (comps == null)
			{
				return false;
			}

			for (var i = 0; i < comps.Count; i++)
			{
				if (comps[i] is not CompProperties_Flickable flick)
				{
					continue;
				}

				if (flick.commandLabelKey == VentOpenCloseCommandKey
				    || flick.compClass?.Name.IndexOf("LouverVent", StringComparison.Ordinal) >= 0)
				{
					return true;
				}
			}

			return false;
		}

		/// <summary>
		/// True while a ventilating door's ventilation switch is on.
		/// The door's own open state does not matter: an open door with ventilation on
		/// still uses vent room merging.
		/// </summary>
		public static bool IsDoorVentilationActive(Building building)
		{
			if (building is not Building_Door door || !door.Spawned)
			{
				return false;
			}

			if (!IsVentilatingDoor(building))
			{
				return false;
			}

			var flick = building.GetComp<CompFlickable>();
			return flick != null && flick.SwitchIsOn;
		}

		private static void ApplyVentilatingDoorProfile(
			Building building,
			ThermalBuildingExtension ext,
			ref ResolvedThermalProfile profile)
		{
			if (!IsVentilatingDoor(building))
			{
				return;
			}

			// An extension that assigns a role other than Door keeps that role.
			if (ext != null && NormalizeRole(building, ext.role) != ThermalBuildingRole.Door)
			{
				return;
			}

			if (IsDoorVentilationActive(building))
			{
				AlignVentilatingDoorRotation(building);
				profile = new ResolvedThermalProfile(
					ThermalBuildingRole.Ventilation,
					ResolveExchangeCoeff(ThermalBuildingRole.Ventilation, null),
					fromExtension: ext != null);
				return;
			}

			var doorCoeff = ext?.HasThermalExchangeCoeff == true && ext.role == ThermalBuildingRole.Door
				? ext.thermalExchangeCoeff
				: profile.Role == ThermalBuildingRole.Door
					? profile.ThermalExchangeCoeff
					: Settings.doorExchangeCoeff.Value;

			profile = new ResolvedThermalProfile(
				ThermalBuildingRole.Door,
				doorCoeff,
				fromExtension: ext != null || profile.FromExtension);
		}

		/// <summary>
		/// Vent links follow the building rotation. A 1x1 door only gets its wall-based
		/// rotation when it is drawn, so resolve the same facing the louver door uses
		/// for its own temperature equalization.
		/// </summary>
		private static void AlignVentilatingDoorRotation(Building building)
		{
			if (!building.Spawned || building.Map == null || building.def.size != IntVec2.One)
			{
				return;
			}

			var rotation = DoorUtility.DoorRotationAt(
				building.Position,
				building.Map,
				building.def.building.preferConnectingToFences);
			if (building.Rotation != rotation)
			{
				building.Rotation = rotation;
			}
		}
	}
}
