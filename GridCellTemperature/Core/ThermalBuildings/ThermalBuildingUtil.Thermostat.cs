using RimWorld;
using Verse;

namespace GridCellTemperature.Core
{
	// [EN] Generic thermostat gate for ventilation buildings. Any vent-role building that exposes a
	// target temperature (CompTempControl, e.g. AutoVents / ProgrammableVents / any mod vent built on
	// Building_TempControl) is opened or closed here from the grid temperatures, so the mod does not
	// depend on each mod's own internal open/closed flag. Vanilla vents can opt in via settings.
	// [KR] 환풍 역할 건물에 대한 범용 온도 게이트입니다. 목표 온도(CompTempControl)를 가진 모든
	// 환풍구(AutoVents, ProgrammableVents 등 Building_TempControl 기반 모드 환풍구)를 그리드 온도로
	// 직접 열고 닫으므로, 모드별 내부 열림 플래그에 의존하지 않습니다. 바닐라 환풍구는 설정으로 선택 적용합니다.
	public static partial class ThermalBuildingUtil
	{
		/// <summary>
		/// [EN] Returns the thermostat target for a ventilation building, if it has one.
		/// [KR] 환풍 건물의 온도 조절 목표값을 반환합니다. 목표가 없으면 false를 반환합니다.
		/// </summary>
		public static bool TryGetThermostatTarget(Building building, out float target)
		{
			var comp = building.GetComp<CompTempControl>();
			if (comp != null)
			{
				target = comp.targetTemperature;
				return true;
			}

			if (Settings.vanillaVentThermostat.Value && building.def.thingClass == typeof(Building_Vent))
			{
				target = Settings.vanillaVentTargetTemperature.Value;
				return true;
			}

			target = 0f;
			return false;
		}

		/// <summary>
		/// [EN] True if buildings of this def are thermostat-controlled vents, so the red/blue direction
		/// overlay should be shown for them (placement preview and selection).
		/// [KR] 이 def의 건물이 온도 조절 환풍구인지 여부입니다. 설치 미리보기와 선택 시
		/// 빨강/파랑 방향 표시를 그릴지 판단하는 데 씁니다.
		/// </summary>
		public static bool DefShowsVentDirection(ThingDef def)
		{
			if (def?.building == null)
			{
				return false;
			}

			var isVent = typeof(Building_Vent).IsAssignableFrom(def.thingClass)
			             || ThermalBuildingResolver.HasVentPlaceWorker(def);
			if (!isVent)
			{
				return false;
			}

			if (def.comps != null)
			{
				for (var i = 0; i < def.comps.Count; i++)
				{
					if (def.comps[i] is CompProperties_TempControl)
					{
						return true;
					}
				}
			}

			return Settings.vanillaVentThermostat.Value && def.thingClass == typeof(Building_Vent);
		}

		/// <summary>
		/// [EN] Evaluates the thermostat for one vent. <paramref name="redTemp"/> is the temperature on the
		/// side the vent's red arrow points to; <paramref name="otherTemp"/> is the opposite side.
		/// Returns false if the building has no thermostat (caller keeps normal vent behavior).
		/// [KR] 환풍구 하나의 온도 조절을 평가합니다. redTemp는 빨간 화살표 쪽 온도, otherTemp는 반대쪽 온도입니다.
		/// 온도 조절이 없는 건물이면 false를 반환하며, 호출측은 기존 환풍 동작을 유지합니다.
		/// </summary>
		public static bool TryEvaluateThermostat(Building building, float redTemp, float otherTemp, out bool open)
		{
			open = true;
			if (!TryGetThermostatTarget(building, out var target))
			{
				return false;
			}

			var power = building.GetComp<CompPowerTrader>();
			if (power != null && !power.PowerOn)
			{
				open = false;
				return true;
			}

			open = IsOpenForStyle((ThermostatStyle)Settings.thermostatVentStyle.Value, redTemp, otherTemp, target);
			return true;
		}

		/// <summary>
		/// [EN] Selectable thermostat styles. Each style decides whether equalizing through the vent
		/// helps the red side reach the target. Examples are the two Steam mods named in the settings.
		/// [KR] 선택 가능한 온도 조절 방식입니다. 각 방식은 환풍구를 통한 평형화가 빨간 쪽을 목표 온도에
		/// 가깝게 하는지 판단합니다. 설정 설명에는 Steam 모드 두 개를 예시로 씁니다.
		/// </summary>
		public enum ThermostatStyle
		{
			/// <summary>AutoVents (2223332301, 3528642656) rule.</summary>
			AutoVents = 0,
			/// <summary>ProgrammableVents (824131713) rule.</summary>
			ProgrammableVents = 1,
			/// <summary>Opens only to warm the red side up toward the target.</summary>
			HeatOnly = 2,
			/// <summary>Opens only to cool the red side down toward the target.</summary>
			CoolOnly = 3,
		}

		private static bool IsOpenForStyle(ThermostatStyle style, float redTemp, float otherTemp, float target)
		{
			switch (style)
			{
				case ThermostatStyle.ProgrammableVents:
					return IsProgrammableRuleOpen(redTemp, otherTemp, target);
				case ThermostatStyle.HeatOnly:
					return redTemp < target && otherTemp > redTemp;
				case ThermostatStyle.CoolOnly:
					return redTemp > target && otherTemp < redTemp;
				default:
					return IsAutoVentRuleOpen(redTemp, otherTemp, target);
			}
		}

		/// <summary>
		/// [EN] AutoVents rule: closed when the red side sits between the target and the other side
		/// (equalizing would move it away from the target), or when both sides are already equal.
		/// [KR] AutoVents 규칙: 빨간 쪽 온도가 목표와 반대쪽 온도 사이에 있거나(평형화하면 목표에서 멀어짐)
		/// 두 쪽이 같으면 닫습니다.
		/// </summary>
		private static bool IsAutoVentRuleOpen(float redTemp, float otherTemp, float target)
		{
			var closed = redTemp == target
			             || redTemp == otherTemp
			             || (redTemp < target && redTemp > otherTemp)
			             || (redTemp > target && redTemp < otherTemp);
			return !closed;
		}

		/// <summary>
		/// [EN] ProgrammableVents rule: open only when the target lies between the two sides, i.e. the
		/// air is not blocked from helping; closed when both sides are on the same side of the target.
		/// [KR] ProgrammableVents 규칙: 목표 온도가 두 쪽 사이에 있을 때만 엽니다. 두 쪽이 모두 목표보다
		/// 높거나 모두 낮으면 닫습니다.
		/// </summary>
		private static bool IsProgrammableRuleOpen(float redTemp, float otherTemp, float target)
		{
			var closed = (redTemp > target && otherTemp > target)
			             || (redTemp < target && otherTemp < target);
			return !closed;
		}
	}
}
