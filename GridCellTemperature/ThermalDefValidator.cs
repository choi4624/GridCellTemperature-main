using GridCellTemperature.Core;
using GridCellTemperature.Defs;
using Verse;

namespace GridCellTemperature
{
	[StaticConstructorOnStartup]
	public static class ThermalDefValidator
	{
		static ThermalDefValidator()
		{
			foreach (var def in DefDatabase<ThingDef>.AllDefsListForReading)
			{
				if (def.building == null)
				{
					continue;
				}

				var ext = def.GetModExtension<ThermalBuildingExtension>();
				if (ext == null)
				{
					continue;
				}

				if (ext.RequiresThermalExchangeCoeff
				    && !ext.HasThermalExchangeCoeff
				    && !ThermalBuildingResolver.RoleUsesSettingsExchangeCoeff(ext.role))
				{
					Mod.Warning(
						$"ThingDef '{def.defName}' has role {ext.role} but thermalExchangeCoeff is not set.");
				}
			}
		}
	}
}
