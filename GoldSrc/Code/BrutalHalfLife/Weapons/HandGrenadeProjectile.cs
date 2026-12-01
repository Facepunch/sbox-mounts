using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Hide]
public sealed class HandGrenadeProjectile : TimedGrenade
{
	const string ModelPath = "mount://bhl/bhl_v3/models/w_grenade.mdl.vmdl";
	const float FuseLength = 3;

	internal override float GravityScale => 0.7f;

	internal static void Launch( GameObject owner, Vector3 origin, Vector3 velocity, GameMount mount )
	{
		var grenade = Spawn<HandGrenadeProjectile>( owner, origin, velocity, FuseLength, "Hand grenade", ModelPath, effectsMount: mount );
		var spin = new Vector3( Game.Random.Float( 0, 70 ), Game.Random.Float( 0, 70 ), Game.Random.Float( 0, 70 ) );
		grenade.GetComponent<Rigidbody>().AngularVelocity = spin * 1f.DegreeToRadian();
	}

	protected override void OnStart() => GetComponent<ModelRenderer>()?.SetBodyGroup( "grenade", 1 );

	internal override void Detonate()
	{
		const float damage = 100;
		var floor = TraceExplosionSurface();
		var origin = floor.Hit ? floor.EndPosition + floor.Normal * 30 : WorldPosition;
		var underwater = WaterBody.Find( Scene, origin ).IsValid();
		Blast.DamageInRadius( GameObject, Thrower, origin, damage, damage * 2.5f, "blast" );
		if ( underwater )
			EffectsMount?.NpcAudio.Emit( "weapons/explode_water.wav", origin, pitch: Game.Random.Int( 90, 110 ) * 0.01f, attenuation: 0.5f );
		else
		{
			var report = Game.Random.Int( 3, 5 );
			EffectsMount?.NpcAudio.Emit( $"weapons/explode{report}.wav", origin,
				pitch: Game.Random.Int( 86, report == 5 ? 115 : 125 ) * 0.01f, attenuation: 0.5f );
			EffectsMount?.NpcAudio.Emit( $"weapons/explode{Game.Random.Int( 3, 5 )}_distant.wav", origin,
				pitch: Game.Random.Int( 96, 104 ) * 0.01f, attenuation: 0 );
		}
		GrenadeExplosion.Show( origin, floor.Hit, floor.EndPosition, floor.Normal, underwater );
	}
}
