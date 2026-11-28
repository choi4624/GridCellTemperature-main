// Harmony patches for RimWorld.GlobalControls: substitutes the grid's own temperature string
// into the bottom-left overlay, and transpiles GlobalControlsOnGUI's layout constants so the
// (now potentially two-line, in dev mode) temperature label rect is not clipped.
//
// RimWorld.GlobalControls에 대한 Harmony 패치입니다. 좌하단 오버레이에 표시되는 온도 문자열을
// 그리드에서 만든 문자열로 교체하고, GlobalControlsOnGUI의 레이아웃 상수를 트랜스파일러로 수정하여
// (개발자 모드에서는 두 줄이 될 수 있는) 온도 라벨 영역이 잘리지 않도록 합니다.

using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using GridCellTemperature.Core;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace GridCellTemperature.Access
{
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
			GlobalControls_GlobalControlsOnGUI_DevTempLayout.LastLabel = __result;
		}
	}

	/// <summary>
	/// Dev outdoor debug is two lines; expand the temperature label rect so it is not clipped.
	/// 개발자 모드의 야외 디버그 표시는 두 줄이므로, 온도 라벨 영역을 넓혀서 잘리지 않게 합니다.
	/// </summary>
	/// <remarks>
	/// EN: This is an IL transpiler, which is inherently fragile — it matches vanilla's layout by
	/// locating a specific <c>Rect</c> constructor call and a small set of known float literals
	/// (26f / 293f / 100f) near the <c>TemperatureString</c> call site. If a future game update
	/// changes those literals or reorders the IL, the pattern match silently fails (and falls back
	/// to vanilla layout via <see cref="Mod.Warning"/>-free no-op) rather than crashing, but the
	/// dev-mode label may clip again.
	/// KO: 이 코드는 IL 트랜스파일러이기 때문에 본질적으로 깨지기 쉽습니다. <c>TemperatureString</c>
	/// 호출 지점 근처에서 특정 <c>Rect</c> 생성자 호출과 알려진 float 리터럴(26f / 293f / 100f) 몇
	/// 개를 찾아 바닐라 레이아웃과 매칭시킵니다. 이후 게임 업데이트로 리터럴 값이나 IL 순서가
	/// 바뀌면 패턴 매칭이 조용히 실패할 수 있으며(크래시 대신 원래 레이아웃으로 되돌아감), 그 경우
	/// 개발자 모드 라벨이 다시 잘릴 수 있습니다.
	/// </remarks>
	[HarmonyPatch(typeof(GlobalControls), nameof(GlobalControls.GlobalControlsOnGUI))]
	public static class GlobalControls_GlobalControlsOnGUI_DevTempLayout
	{
		internal static string LastLabel;
		private static string _measuredLabel;
		private static float _measuredHeight = 26f;

		/// <summary>
		/// The rect is built before TemperatureString runs, so this measures last frame's text.
		/// The dev line count depends on the readout settings, so a fixed height would clip.
		/// 영역은 TemperatureString보다 먼저 만들어지므로 지난 프레임 문자열로 잽니다.
		/// 개발자 표시 줄 수는 설정에 따라 달라서 고정 높이면 잘립니다.
		/// </summary>
		public static float TemperatureLabelHeight()
		{
			if (!Prefs.DevMode)
			{
				return 26f;
			}

			if (LastLabel == null)
			{
				return 48f;
			}

			if (!ReferenceEquals(LastLabel, _measuredLabel))
			{
				_measuredLabel = LastLabel;
				_measuredHeight = Mathf.Max(26f, Text.CalcHeight(LastLabel, TemperatureLabelWidth()));
			}

			return _measuredHeight;
		}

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
}
