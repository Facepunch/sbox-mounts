using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Hide]
public sealed class BfgBolt : NpcProjectile
{
	internal const string SpritePath = "mount://bhl/bhl_v3/sprites/bfgbolt.spr";
	const float ImpactRadius = 500;
	const float RadiationRadius = 320;
	const float RadiationDuration = 9;

	SpriteRenderer _sprite;
	TimeUntil _nextPulse;
	TimeUntil _radiationEnds;
	[Sync( SyncFlags.FromHost )] bool Impacted { get; set; }

	internal override float LaunchSpeed => 1200;
	internal override string HitTag => "blast";

	protected override void OnStart()
	{
		if ( Impacted || Application.IsDedicatedServer || ModelMount?.GetIndexedSprite( "bfgbolt" ) is not { } sprite ) return;
		var frame = sprite.Animations[0].Frames[0].Texture;
		_sprite = GameObject.AddComponent<SpriteRenderer>();
		_sprite.Sprite = sprite;
		_sprite.Additive = true;
		_sprite.Size = new Vector2( frame.Width, frame.Height ) * 0.4f;
	}

	internal override SceneTrace FlightTrace( Vector3 start, Vector3 end ) => base.FlightTrace( start, end ).WithoutTags( "trigger" );

	internal override void HandleContact( SceneTraceResult hit )
	{
		WorldPosition = hit.EndPosition + hit.Normal;
		Velocity = Vector3.Zero;
		Impacted = true;
		_nextPulse = 0.21f;
		_radiationEnds = RadiationDuration;
		Blast.DamageInRadius( GameObject, Shooter, WorldPosition, Damage, ImpactRadius, HitTag, "alwaysgib" );
		ShowImpact( WorldPosition );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Impacted )
		{
			base.OnFixedUpdate();
			return;
		}
		if ( !Networking.IsHost ) return;
		if ( _radiationEnds <= 0 )
		{
			GameObject.Destroy();
			return;
		}
		if ( _nextPulse > 0 ) return;

		_nextPulse = 1;
		var victims = Scene.FindInPhysics( new Sphere( WorldPosition, RadiationRadius ) )
			.Select( obj => obj.GetComponentInParent<IDamageable>() ).OfType<Component>().Distinct().ToArray();
		foreach ( var victim in victims )
		{
			if ( !victim.IsValid() || !ReceivesRadiation( victim ) || victim is not IDamageable { Health: > 0 } damageable ) continue;
			var damage = new DamageInfo( 1, Shooter, GameObject ) { Origin = WorldPosition, Position = victim.WorldPosition };
			damage.Tags.Add( "radiation" );
			damage.Tags.Add( "nevergib" );
			damageable.OnDamage( damage );
		}
	}

	static bool ReceivesRadiation( Component victim )
	{
		if ( victim.GetComponentInParent<PlayerController>().IsValid() ) return true;
		return victim is Npc npc && npc.Definition?.ClassName is
			"monster_scientist" or "monster_barney" or "monster_alien_grunt" or
			"monster_human_grunt" or "monster_alien_slave" or "monster_human_assassin";
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowImpact( Vector3 position )
	{
		if ( _sprite.IsValid() ) _sprite.Enabled = false;
		if ( Application.IsDedicatedServer || ModelMount is not { } mount ) return;
		NpcAudio.Play( mount.NpcAudio.Find( "weapons/bfgexplo.wav" ), position,
			pitch: Game.Random.Float( 0.9f, 1.3f ), attenuation: 0.5f );
		// The impact message plays the flash separately from the projectile's green wave.
		if ( Blast.SpriteEffect( "BFG impact flash", "bfghit", position, Game.Random.Float( 1.4f, 2.4f ),
			Game.Random.Int( 25, 35 ), mount: mount ) is { } flash )
			flash.GetComponent<SpriteRenderer>().Color = new Color32( 255, 255, 255, (byte)Game.Random.Int( 180, 255 ) );
		BfgImpactLight.Show( position );
		if ( Blast.SpriteEffect( "BFG impact wave", "wave", position, 0.5f, 10, mount: mount ) is { } wave )
			wave.GetComponent<SpriteRenderer>().Color = new Color32( 170, 200, 170, 200 );
	}
}
