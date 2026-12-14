using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace GridCellTemperature.Core
{
	/// <summary>
	/// Treats a Logical Floors stair/ladder pair as a bidirectional cell heat exchanger:
	/// read each landing cell's GCT temperature, move at most half the gap via PushHeat so the
	/// two cells meet without overshoot, then let normal diffusion spread into each floor.
	/// LF StairAir.Temperature is suppressed; gas/vacuum exchange in StairAir.Exchange still run.
	/// Logical Floors 계단·사다리를 쌍방향 셀 열교환기로 다룹니다. 양끝 GCT 온도를 읽고
	/// 간격의 절반까지만 PushHeat로 옮겨 overshoot 없이 맞춘 뒤, 층 안 확산에 맡깁니다.
	/// LF StairAir.Temperature는 막고, Exchange의 가스·진공은 그대로 둡니다.
	/// </summary>
	public static class StairHeatExchanger
	{
		private const float SleepEpsilon = 0.05f;
		private const float MaxTransferFraction = 0.5f;

		private static bool _bound;
		private static bool _bindFailed;
		private static Type _ladderType;
		private static MethodInfo _transitCellAt;
		private static PropertyInfo _lowerFloor;
		private static PropertyInfo _upperFloor;
		private static PropertyInfo _airOpen;
		private static PropertyInfo _leadsUp;

		public static void Install(Harmony harmony)
		{
			if (_bound || _bindFailed)
			{
				return;
			}

			if (ModLister.GetActiveModWithIdentifier("moont.dd.logicalfloors", true) == null)
			{
				_bindFailed = true;
				return;
			}

			try
			{
				_ladderType = AccessTools.TypeByName("LogicalFloors.Building_FloorLadder");
				var stairAir = AccessTools.TypeByName("LogicalFloors.StairAir");
				var temperature = stairAir == null ? null : AccessTools.DeclaredMethod(stairAir, "Temperature");
				var exchange = stairAir == null ? null : AccessTools.DeclaredMethod(stairAir, "Exchange");
				if (_ladderType == null || temperature == null || exchange == null)
				{
					throw new InvalidOperationException("Logical Floors stair types were not found.");
				}

				_transitCellAt = AccessTools.Method(_ladderType, "TransitCellAt", new[] { typeof(int) });
				_lowerFloor = AccessTools.Property(_ladderType, "LowerFloor");
				_upperFloor = AccessTools.Property(_ladderType, "UpperFloor");
				_airOpen = AccessTools.Property(_ladderType, "AirOpen");
				_leadsUp = AccessTools.Property(_ladderType, "LeadsUp");
				if (_transitCellAt == null || _lowerFloor == null || _upperFloor == null
				    || _airOpen == null || _leadsUp == null)
				{
					throw new InvalidOperationException("Logical Floors stair API was not recognized.");
				}

				// Always suppress LF room-average Temperature; GCT owns stair heat when enabled.
				// LF 방 평균 Temperature는 항상 막고, 설정이 켜져 있으면 GCT가 계단 열을 담당합니다.
				harmony.Patch(temperature, prefix: new HarmonyMethod(typeof(StairHeatExchanger), nameof(SuppressLfTemperature)));
				harmony.Patch(exchange, postfix: new HarmonyMethod(typeof(StairHeatExchanger), nameof(ExchangePostfix)));
				_bound = true;
			}
			catch (Exception e)
			{
				_bindFailed = true;
				Mod.Warning("Stair heat exchanger was not installed: " + e.Message);
			}
		}

		private static bool SuppressLfTemperature() => false;

		private static void ExchangePostfix(object stairs)
		{
			if (!Settings.logicalFloorsStairHeatExchange.Value || stairs is not Building building)
			{
				return;
			}

			TryExchange(building);
		}

		public static void TryExchange(Building stairs)
		{
			if (stairs?.Map == null || !_bound || _ladderType == null || !_ladderType.IsInstanceOfType(stairs))
			{
				return;
			}

			var map = stairs.Map;
			if (!LogicalFloorsBridge.UsePerFloorTemperature(map))
			{
				return;
			}

			try
			{
				if (_airOpen.GetValue(stairs) is bool open && !open)
				{
					return;
				}

				if (_leadsUp.GetValue(stairs) is bool up && !up)
				{
					// Exchange is only invoked from the up-leading end; keep the same rule.
					// Exchange는 올라가는 쪽에서만 호출됩니다. 같은 규칙을 유지합니다.
					return;
				}

				var lowerFloor = (int)_lowerFloor.GetValue(stairs);
				var upperFloor = (int)_upperFloor.GetValue(stairs);
				var lowCell = (IntVec3)_transitCellAt.Invoke(stairs, new object[] { lowerFloor });
				var highCell = (IntVec3)_transitCellAt.Invoke(stairs, new object[] { upperFloor });
				if (!lowCell.InBounds(map) || !highCell.InBounds(map))
				{
					return;
				}

				var lowRoom = LogicalFloorsBridge.RoomOnFloor(map, lowerFloor, lowCell);
				var highRoom = LogicalFloorsBridge.RoomOnFloor(map, upperFloor, highCell);
				if (lowRoom == null || highRoom == null || lowRoom.IsDoorway || highRoom.IsDoorway)
				{
					return;
				}

				var lowOutdoor = lowRoom.UsesOutdoorTemperature;
				var highOutdoor = highRoom.UsesOutdoorTemperature;
				if (lowOutdoor && highOutdoor)
				{
					return;
				}

				var tLow = TemperatureGrid.GetTemperatureOnFloor(map, lowerFloor, lowCell);
				var tHigh = TemperatureGrid.GetTemperatureOnFloor(map, upperFloor, highCell);

				if (lowOutdoor)
				{
					PushToward(map, upperFloor, highCell, tHigh, tLow);
					return;
				}

				if (highOutdoor)
				{
					PushToward(map, lowerFloor, lowCell, tLow, tHigh);
					return;
				}

				var delta = tLow - tHigh;
				if (Mathf.Abs(delta) < SleepEpsilon)
				{
					return;
				}

				// Equal thermal mass at the two landing cells: move at most half the gap.
				// 양끝 칸 열용량을 같다고 보고 간격의 절반까지만 옮깁니다.
				var transfer = Mathf.Clamp(delta * MaxTransferFraction, -Mathf.Abs(delta) * MaxTransferFraction, Mathf.Abs(delta) * MaxTransferFraction);
				if (Mathf.Abs(transfer) < SleepEpsilon * 0.5f)
				{
					return;
				}

				TemperatureGrid.PushHeatOnFloor(map, lowerFloor, lowCell, -transfer);
				TemperatureGrid.PushHeatOnFloor(map, upperFloor, highCell, transfer);
			}
			catch (Exception e)
			{
				Mod.Warning("Stair heat exchange failed: " + e.Message);
			}
		}

		private static void PushToward(Map map, int floor, IntVec3 cell, float current, float target)
		{
			var delta = target - current;
			if (Mathf.Abs(delta) < SleepEpsilon)
			{
				return;
			}

			var transfer = Mathf.Clamp(delta * MaxTransferFraction, -Mathf.Abs(delta) * MaxTransferFraction, Mathf.Abs(delta) * MaxTransferFraction);
			TemperatureGrid.PushHeatOnFloor(map, floor, cell, transfer);
		}
	}
}
