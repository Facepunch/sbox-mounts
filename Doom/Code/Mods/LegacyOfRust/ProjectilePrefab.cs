using Doom.LegacyOfRust;

namespace Doom;

partial class ThingPrefabLoader
{
	private void ConfigureLegacyProjectile( GameObject go, Projectile projectile, float scale )
	{
		projectile.Pierces = type == Projectiles.Heatwave;
		bool incinerator = type == Projectiles.IncineratorFlame;
		if ( !incinerator && type != Projectiles.VassagoFlame ) return;
		if ( incinerator ) projectile.FlightDuration = 17f / 35;
		var fire = go.AddComponent<BurningImpact>();
		fire.Incinerator = incinerator;
		fire.Range = (incinerator ? 64 : 128) * scale;
		fire.Crackles = [LoadSound( "DSINCHT1" ), LoadSound( "DSINCHT2" ), LoadSound( "DSINCHT3" )];
	}
}
