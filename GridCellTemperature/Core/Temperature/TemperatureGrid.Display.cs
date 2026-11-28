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
				if (Settings.devShowOutdoorReservoir.Value)
				{
					__result += "\n" + GetDevOutdoorReservoirString();
				}

				if (Settings.devShowOutdoorCell.Value)
				{
					__result += "\n" + GetDevOutdoorCellString(cellTemperature);
				}

				if (Settings.devShowCellInfo.Value)
				{
					__result += "\n" + GetDevCellDebugString(c);
				}

				if (Settings.devShowRegions.Value)
				{
					var frame = Time.frameCount;
					if (_regionReport == null || frame - _regionReportFrame >= 60)
					{
						try
						{
							_regionReport = LogicalFloorsBridge.RegionReport(_map, _floor);
						}
						catch (System.Exception e)
						{
							_regionReport = e.GetType().Name + ": " + e.Message;
						}

						_regionReportFrame = frame;
					}

					__result += "\n" + _regionReport;
				}

				if (Settings.devShowFloorInfo.Value && LogicalFloorsBridge.IsModLoaded)
				{
					__result += "\n" + LogicalFloorsBridge.FloorReport(_map, _floor);
				}
			}
		}

		/// <summary>
		/// Dev readout of this grid: rooms and air cells it found, how the cell under the mouse is
		/// classified, its roof and terrain, and how many ticks have run. Floor independent.
		/// 이 그리드의 개발자 표시입니다. 찾은 방과 공기 칸 수, 마우스 칸의 분류, 지붕과 지형,
		/// 진행된 틱 수를 보여 줍니다. 층과 무관합니다.
		/// </summary>
		private string GetDevCellDebugString(IntVec3 c)
		{
			var index = CellIndicesUtility.CellToIndex(c, _map.Size.x);
			var kind = _outdoorCellGrid[index]
				? "GridCellTemperature.DevCellOutdoor".Translate().RawText
				: _airCellGrid[index]
					? "GridCellTemperature.DevCellAir".Translate().RawText
					: "GridCellTemperature.DevCellWall".Translate().RawText;

			return string.Format(
				"GridCellTemperature.DevCellLine".Translate().RawText,
				_roomTemperatures.Count,
				_indoorCellCount,
				_outdoorCellCount,
				kind,
				DevRoofName(index),
				LogicalFloorsBridge.TerrainName(_map, _floor, c),
				_simTicks);
		}

		private string DevRoofName(int index)
		{
			int kind;
			if (_hasFloorSnapshot && _roofKinds != null && index < _roofKinds.Length)
			{
				kind = _roofKinds[index];
			}
			else
			{
				var roof = _map.roofGrid.RoofAt(index);
				kind = roof == null ? 0 : roof.isThickRoof ? 2 : 1;
			}

			return kind switch
			{
				2 => "GridCellTemperature.DevRoofThick".Translate().RawText,
				1 => "GridCellTemperature.DevRoofThin".Translate().RawText,
				_ => "GridCellTemperature.DevRoofNone".Translate().RawText,
			};
		}

		private string GetDevOutdoorReservoirString()
		{
			return "GridCellTemperature.DevOutdoorTemperatureLine1".Translate(
				BaseOutdoorTemperature.ToStringTemperature("F1"),
				Mathf.RoundToInt(OutdoorThermalMass).ToString());
		}

		private string GetDevOutdoorCellString(float cellTemperature)
		{
			return "GridCellTemperature.DevOutdoorTemperatureLine2".Translate(
				FormatSignedTemperature(OutdoorTemperatureOffset),
				cellTemperature.ToStringTemperature("F1"),
				EffectiveOutdoorTemperature.ToStringTemperature("F1"));
		}

		private static string FormatSignedTemperature(float celsius)
		{
			var text = celsius.ToStringTemperature("F2");
			return celsius > 0f ? "+" + text : text;
		}
	}
}
