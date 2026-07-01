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

				if (ext.RequiresThermalExchangeCoeff && ext.thermalExchangeCoeff <= 0f)
				{
					Mod.Warning(
						$"ThingDef '{def.defName}' has role {ext.role} but thermalExchangeCoeff is not set (must be > 0).");
				}

				if (ext.role == ThermalBuildingRole.Door && ext.doorClosedExchangeCoeff < 0f)
				{
					Mod.Warning(
						$"ThingDef '{def.defName}' is a Door but doorClosedExchangeCoeff is not defined in XML.");
				}
			}
		}
	}
}
