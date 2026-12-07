using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Hide]
public sealed class QuakeRocket : PlayerRocket
{
	internal const string ModelAsset = "mount://bhl/valve/models/rpgrocket.mdl.vmdl";
	internal bool WideDrift { get; set; }

	internal override float IgnitionDelay => 0;
	internal override float SmokeLifetime => 0.8f;
	internal override float MotorVolume => 0.2f;
	internal override GameMount EffectMount => ModelMount;
	internal override SceneTrace FlightTrace( Vector3 start, Vector3 end ) => base.FlightTrace( start, end ).WithoutTags( "trigger" );

	protected override Vector3 FindSpotDirection()
	{
		var drift = WideDrift ? 0.011f : 0.002f;
		var offset = new Vector3( Game.Random.Float( -drift, drift ), Game.Random.Float( -drift, drift ), Game.Random.Float( -drift, drift ) );
		return (WorldRotation.Forward + offset).Normal;
	}

	protected override void Detonate( Vector3 position, Vector3 normal, bool hit )
	{
		var origin = hit ? position + normal * 30 : position;
		var underwater = WaterBody.Find( Scene, origin ).IsValid();
		Blast.DamageInRadius( GameObject, Shooter, origin, NormalDamage ?? Damage, Damage * 2.5f, Damage, "blast" );
		ShowExplosion( origin, position, normal, hit, underwater );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowExplosion( Vector3 origin, Vector3 contact, Vector3 normal, bool hit, bool underwater )
	{
		if ( Application.IsDedicatedServer || ModelMount is not { } mount ) return;

		var sound = underwater ? "weapons/explode_water.wav" : $"weapons/explode{Game.Random.Int( 3, 5 )}.wav";
		NpcAudio.Play( mount.NpcAudio.Find( sound ), origin, attenuation: 0.3f );
		var flash = Blast.SpriteEffect( "Quake rocket explosion", underwater ? "wxplo" : "xplo1", origin, 1, 15, mount: mount );
		if ( underwater )
		{
			Blast.Bubbles( origin, 64, 100, "Quake rocket bubbles", mount );
			return;
		}

		ExplosionParticles.Spawn( origin, flash , Sandbox.Mounting.Directory.Get( "bhl" ) as GameMount );
		if ( hit )
		{
			ImpactDecal.Place( contact, normal, $"scorch{Game.Random.Int( 1, 2 )}", 48, mount );
			for ( var i = 0; i < 2; ++i ) SparkShower.Spawn( origin, normal, mount );
		}
	}
}
