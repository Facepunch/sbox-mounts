using GoldSrc.HalfLife;

namespace GoldSrc.OpposingForce;

[Hide]
public sealed class DisplacerBall : NpcProjectile
{
	private const string ProjectileAsset = "mount://opfor/gearbox/sprites/disp_ring.spr";
	private const float BlastDamage = 250;
	private static readonly HashSet<string> Displaceable =
	[
		"monster_bloater", "monster_snark", "monster_shockroach", "monster_rat", "monster_alien_babyvoltigore",
		"monster_babycrab", "monster_cockroach", "monster_flyer_flock", "monster_headcrab", "monster_leech",
		"monster_alien_controller", "monster_alien_slave", "monster_barney", "monster_bullchicken",
		"monster_cleansuit_scientist", "monster_houndeye", "monster_human_assassin", "monster_human_grunt",
		"monster_human_grunt_ally", "monster_human_medic_ally", "monster_human_torch_ally", "monster_male_assassin",
		"monster_otis", "monster_pitdrone", "monster_scientist", "monster_zombie", "monster_zombie_barney",
		"monster_zombie_soldier", "monster_alien_grunt", "monster_alien_voltigore", "monster_assassin_repel",
		"monster_grunt_ally_repel", "monster_gonome", "monster_grunt_repel", "monster_ichthyosaur", "monster_shocktrooper"
	];

	private TimeUntil _nextArc, _detonation;
	private bool _impacted;
	private static readonly Color ArcColor = new Color32( 100, 192, 255, 128 );

	internal override float LaunchSpeed => 500;
	internal override string HitTag => "energybeam";

	internal static void Fire( GameObject owner, Ray muzzle ) =>
		Fire<DisplacerBall>( owner, ProjectileAsset, BlastDamage, null, muzzle.Position, muzzle.Forward, null );

	internal static void Departure( GameObject owner, Vector3 origin ) => Fire( owner, new Ray( origin, Vector3.Down ) );

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || Sandbox.Mounting.Directory.Get( "hl1" ) is not GameMount stock ||
			stock.GetIndexedSprite( "exit1" ) is not { } sprite ) return;

		var spriteRenderer = GameObject.AddComponent<SpriteRenderer>();
		spriteRenderer.Sprite = sprite;
		var frame = sprite.Animations[0].Frames[0].Texture;
		spriteRenderer.Size = new Vector2( frame.Width, frame.Height );
		spriteRenderer.Additive = true;
	}

	internal override SceneTrace FlightTrace( Vector3 start, Vector3 end ) =>
		Scene.Trace.Box( BBox.FromPositionAndSize( Vector3.Zero, Vector3.One * 8 ), start, end ).WithoutTags( "trigger" );

	internal override void Guide()
	{
		if ( _nextArc > 0 ) return;
		_nextArc = 0.08f;
		Arc( WorldRotation.Left );
		Arc( WorldRotation.Right );
	}

	private void Arc( Vector3 direction )
	{
		var end = WorldPosition + (direction + Vector3.Random * 0.75f).Normal * 512;
		var trace = Scene.Trace.Ray( WorldPosition, end ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" );
		if ( Shooter.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( Shooter );
		var hit = trace.Run();
		if ( !hit.Hit || hit.StartedSolid ) return;
		var victim = hit.GameObject?.GetComponentInParent<IDamageable>();
		DamageVictim( victim, hit.EndPosition, amount: 25 );
		ShowArc( WorldPosition, hit.EndPosition );
	}

	internal override void HandleContact( SceneTraceResult hit )
	{
		WorldPosition = hit.EndPosition;
		Velocity = Vector3.Zero;
		_impacted = true;
		_detonation = WeaponDamage.Deathmatch ? 0.4f : 0.7f;

		if ( WeaponDamage.Deathmatch && hit.GameObject?.GetComponentInParent<PlayerController>() is { } player &&
			DisplacerTravel.SelectMultiplayerSpawn( player ) is { } spawn )
			DisplacerTravel.Depart( player, spawn );

		if ( hit.GameObject?.GetComponentInParent<Npc>() is { } npc && Displaceable.Contains( npc.ClassName ) )
		{
			var damage = new DamageInfo { Attacker = Shooter, Weapon = GameObject, Origin = WorldPosition, Position = hit.EndPosition,
				Damage = npc.Health + 1 };
			damage.Tags.Add( "nevergib" );
			((IDamageable)npc).OnDamage( damage );
		}

		ModelMount?.NpcAudio.Emit( "weapons/displacer_impact.wav", WorldPosition );
		ShowImpact( WorldPosition );
	}

	protected override void OnFixedUpdate()
	{
		if ( !_impacted )
		{
			base.OnFixedUpdate();
			return;
		}
		if ( !Networking.IsHost || _detonation > 0 ) return;
		Blast.DamageInRadius( GameObject, Shooter, WorldPosition, Damage, 300, "energybeam", "alwaysgib" );
		ModelMount?.NpcAudio.Emit( "weapons/displacer_teleport.wav", WorldPosition );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private static void ShowArc( Vector3 start, Vector3 end )
	{
		if ( !Application.IsDedicatedServer ) EnergyBeam.Show( start, end, ArcColor, "lgtning", "Displacer arc", 4.8f, 0.12f );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private static void ShowImpact( Vector3 position )
	{
		if ( Application.IsDedicatedServer || Sandbox.Mounting.Directory.Get( "opfor" ) is not GameMount mount ) return;
		SonicRing.Spawn( position, Color.White, 800, mount, width: 3, texture: "disp_ring", lifetime: 0.3f );
		Blast.SpriteEffect( "Displacer flare", "exit1", position, 1, 12 );
	}
}
