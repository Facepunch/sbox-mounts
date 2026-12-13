namespace Quake.Mods.Hipnotic;

public sealed class Mjolnir : MeleeWeapon
{
	[Property] public string MissSound { get; set; }
	[Property] public string StrikeSound { get; set; }
	[Property] public string ShockSound { get; set; }
	[Property] public Model Bolt { get; set; }
	protected override float ImpactTime => 0.3f;
	protected override float Reach => 32;
	protected override float Damage => 50;
	public override bool HasPrimaryAmmo() => true;

	protected override void Miss( Ray aim )
	{
		if ( Ammo1 > 15 && Holder is PlayerController player )
		{
			var ground = BulletTrace( new Ray( aim.Position + aim.Forward * Reach, -player.EyeAngles.ToRotation().Up ), 50, 0 ).Run();
			if ( ground.Fraction >= 0.3f )
			{
				bool underwater = LiquidMap.ContainsLiquid( player, player.WorldPosition + Vector3.Up );
				int cells = underwater ? Ammo1 : 15;
				if ( !TakePrimaryAmmo( cells ) ) return;
				NextSwing = 1.5f;
				SetNextPrimaryFire( 1.5f );
				if ( underwater ) Blast.Damage( this, Attacker, player.WorldPosition + Vector3.Up * 24, cells * 35, discharge: true );
				else
				{
					// Start outgoing rays just outside the struck surface.
					var origin = ground.EndPosition + (ground.Hit ? ground.Normal * 0.125f : Vector3.Zero);
					var go = new GameObject( true, "Mjolnir lightning" ) { WorldPosition = origin, WorldRotation = Rotation.LookAt( aim.Forward ), NetworkMode = NetworkMode.Object };
					var storm = go.AddComponent<HammerLightning>();
					storm.Caster = Attacker;
					storm.Bolt = Bolt;
					if ( Networking.IsActive ) go.NetworkSpawn();
					MapAudio.Play( StrikeSound, go.WorldPosition );
					MapAudio.Play( ShockSound, go.WorldPosition );
				}
				return;
			}
		}
		MapAudio.Play( MissSound, Attacker.WorldPosition );
	}
}
