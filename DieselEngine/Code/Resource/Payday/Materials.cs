namespace Diesel;

/// <summary>PAYDAY content policy applied to the shared Diesel material builder.</summary>
static class PaydayMaterials
{
	public static MapMaterials Create( BundleDatabase database, TextureCache textures, string scenePath, string mountIdent,
		EnvironmentSettings environment = null ) => new( database, textures, scenePath, mountIdent, SurfaceMapping.Resolve, AdjustEmission )
		{
			GlobalReflection = environment?.Reflection
		};

	static float AdjustEmission( MaterialDefinition definition, float strength )
	{
		// This shipped LCD's "sun" preset burns out its standby display in s&box.
		// Keep the source preset for lights, other materials and explicit off states.
		return strength > 0 && definition?.Emission == "units/world/props/bank/ticket_dispenser/ticket_dispenser_01_il"
			&& definition.EmissionMultiplier == "sun" ? 4 : strength;
	}
}
