using UnityEngine;
using Verse;

namespace GridCellTemperature.Core
{
	// [EN] UI/inspection string formatting for the mouse-cell temperature readout, including the
	// dev-mode outdoor debug overlay. Called from the main thread only (UI.MouseCell, Harmony
	// patch target). Caches formatted strings to avoid re-allocating every frame.
	// [KR] 마우스 셀 온도 표시를 위한 UI/검사 문자열 포매팅과 개발자 모드 실외 디버그 오버레이를
	// 담당합니다. 메인 스레드에서만 호출됩니다 (UI.MouseCell, Harmony 패치 대상). 매 프레임
	// 재할당을 피하기 위해 포맷된 문자열을 캐시합니다.
	public partial class TemperatureGrid
	{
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
	}
}
