using System;
using GoldSrc.HalfLife;
using Sandbox.Npcs;

namespace GoldSrc.OpposingForce;

[Hide]
public sealed class GrappleTongue : NpcProjectile
{
	private enum TargetSize { None, Small, Medium, Large, Fixed }

	private const string TipModel = "mount://opfor/gearbox/models/v_bgrap_tonguetip.mdl.vmdl";
	private const float Reach = 2048, PullLimit = 450;
	private static readonly Dictionary<string, TargetSize> Targets = new()
	{
		["monster_bloater"] = TargetSize.Small, ["monster_snark"] = TargetSize.Small,
		["monster_shockroach"] = TargetSize.Small, ["monster_rat"] = TargetSize.Small,
		["monster_alien_babyvoltigore"] = TargetSize.Small, ["monster_babycrab"] = TargetSize.Small,
		["monster_cockroach"] = TargetSize.Small, ["monster_flyer_flock"] = TargetSize.Small,
		["monster_headcrab"] = TargetSize.Small, ["monster_leech"] = TargetSize.Small, ["monster_penguin"] = TargetSize.Small,

		["monster_alien_controller"] = TargetSize.Medium, ["monster_alien_slave"] = TargetSize.Medium,
		["monster_barney"] = TargetSize.Medium, ["monster_bullchicken"] = TargetSize.Medium,
		["monster_cleansuit_scientist"] = TargetSize.Medium, ["monster_houndeye"] = TargetSize.Medium,
		["monster_human_assassin"] = TargetSize.Medium, ["monster_human_grunt"] = TargetSize.Medium,
		["monster_human_grunt_ally"] = TargetSize.Medium, ["monster_human_medic_ally"] = TargetSize.Medium,
		["monster_human_torch_ally"] = TargetSize.Medium, ["monster_male_assassin"] = TargetSize.Medium,
		["monster_otis"] = TargetSize.Medium, ["monster_pitdrone"] = TargetSize.Medium,
		["monster_scientist"] = TargetSize.Medium, ["monster_zombie"] = TargetSize.Medium,
		["monster_zombie_barney"] = TargetSize.Medium, ["monster_zombie_soldier"] = TargetSize.Medium,

		["monster_alien_grunt"] = TargetSize.Large, ["monster_alien_voltigore"] = TargetSize.Large,
		["monster_assassin_repel"] = TargetSize.Large, ["monster_grunt_ally_repel"] = TargetSize.Large,
		["monster_bigmomma"] = TargetSize.Large, ["monster_gargantua"] = TargetSize.Large,
		["monster_geneworm"] = TargetSize.Large, ["monster_gonome"] = TargetSize.Large,
		["monster_grunt_repel"] = TargetSize.Large, ["monster_ichthyosaur"] = TargetSize.Large,
		["monster_nihilanth"] = TargetSize.Large, ["monster_pitworm"] = TargetSize.Large,
		["monster_pitworm_up"] = TargetSize.Large, ["monster_shocktrooper"] = TargetSize.Large,

		["monster_barnacle"] = TargetSize.Fixed, ["monster_sitting_cleansuit_scientist"] = TargetSize.Fixed,
		["monster_sitting_scientist"] = TargetSize.Fixed, ["monster_tentacle"] = TargetSize.Fixed
	};

	[Property] public BarnacleGrapple Weapon { get; set; }
	[Sync( SyncFlags.FromHost )] public bool PullsPlayer { get; private set; }

	private GameObject Anchor { get; set; }
	private Vector3 Offset { get; set; }
	private TargetSize Size { get; set; }

	private Vector3 _origin;
	private TimeUntil _nextBite;
	private Rigidbody _pulledBody;
	private float _savedGravity;
	private LineRenderer _line;

	internal static GrappleTongue Launch( BarnacleGrapple weapon, Vector3 origin, Vector3 aim ) =>
		Fire<GrappleTongue>( weapon.Owner.GameObject, TipModel, 25, null, origin, aim, 0, tongue =>
		{
			tongue.Weapon = weapon;
			tongue._origin = origin;
		} );

	internal override void Guide()
	{
		var maxSpeed = WeaponDamage.Deathmatch ? 2000 : 1600;
		Velocity = WorldRotation.Forward * MathF.Min( Velocity.Length + 400 * Time.Delta / 0.02f, maxSpeed );
	}

	internal override SceneTrace FlightTrace( Vector3 start, Vector3 end ) =>
		base.FlightTrace( start, end ).WithoutTags( "trigger" );

	internal override void HandleContact( SceneTraceResult hit )
	{
		if ( !hit.GameObject.IsValid() )
		{
			Weapon?.StopPull( true );
			return;
		}

		var body = hit.GameObject.GetComponentInParent<PlayerController>();
		var npc = hit.GameObject.GetComponentInParent<Npc>();
		var plant = hit.GameObject.GetComponentInParent<SporePlant>();
		var fixedSurface = hit.Surface?.ResourcePath?.StartsWith( OpposingForceMount.GrappleSurfaceRoot, StringComparison.OrdinalIgnoreCase ) == true ||
			hit.GameObject.Tags.Has( "grapple" ) || plant.IsValid();

		Size = fixedSurface ? TargetSize.Fixed : body.IsValid() ? TargetSize.Medium
			: npc.IsValid() && npc.ClassName is { } name ? Targets.GetValueOrDefault( name ) : TargetSize.None;
		if ( Size == TargetSize.None )
		{
			Weapon?.StopPull( true );
			return;
		}

		Anchor = body?.GameObject ?? npc?.GameObject ?? plant?.GameObject ?? hit.GameObject;
		Offset = Anchor.WorldTransform.PointToLocal( hit.EndPosition );
		WorldPosition = hit.EndPosition;
		Velocity = Vector3.Zero;
		_nextBite = 0.5f;
		PullsPlayer = Size >= TargetSize.Medium;
		Weapon?.Latch( PullsPlayer );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost )
		{
			if ( PullsPlayer && Weapon.IsValid() && Weapon.Owner.IsValid() )
				Pull( Weapon.Owner, WorldPosition );
			return;
		}

		if ( Size == TargetSize.None )
		{
			if ( !Weapon.IsValid() || WorldPosition.DistanceSquared( _origin ) > Reach * Reach || Age > 3 )
			{
				if ( Weapon.IsValid() ) Weapon.StopPull( true );
				else GameObject.Destroy();
				return;
			}
			base.OnFixedUpdate();
			return;
		}

		if ( !Anchor.IsValid() || !Weapon.IsValid() || !Weapon.Owner.IsValid() )
		{
			if ( Weapon.IsValid() ) Weapon.StopPull( true );
			else GameObject.Destroy();
			return;
		}

		var owner = Weapon.Owner;
		var endpoint = Anchor.WorldTransform.PointToWorld( Offset );
		WorldPosition = endpoint;
		if ( Size == TargetSize.Small && Anchor.GetComponent<BaseNpc>() is { } npc )
		{
			var body = npc.GetComponent<Rigidbody>();
			if ( body.IsValid() ) npc.Launch( PullVelocity( body.Velocity, owner.WorldPosition - endpoint ) );
		}
		Bite( owner );

		if ( PullsPlayer ) Pull( owner, endpoint );
	}

	private static Vector3 PullVelocity( Vector3 velocity, Vector3 displacement )
	{
		var next = velocity + displacement * (Time.Delta / 0.02f);
		return next.LengthSquared <= PullLimit * PullLimit ? next : next.Normal * PullLimit;
	}

	private void Pull( PlayerController player, Vector3 endpoint )
	{
		if ( player.IsProxy || !player.Body.IsValid() ) return;
		var body = player.Body;
		if ( _pulledBody != body )
		{
			_pulledBody = body;
			_savedGravity = body.GravityScale;
		}
		player.PreventGrounding( 0.08f );
		body.GravityScale = 0;
		var displacement = endpoint - player.WorldPosition - Vector3.Up * (player.BodyHeight * 0.5f);
		body.Velocity = PullVelocity( body.Velocity, displacement );
	}

	private void Bite( PlayerController owner )
	{
		if ( Size == TargetSize.Fixed || _nextBite > 0 ) return;

		var aim = new Ray( owner.EyePosition, Weapon.AttackDirection );
		var trace = Scene.Trace.Ray( aim.Position, aim.Position + aim.Forward * 16 ).UseHitboxes()
			.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( owner.GameObject ).WithoutTags( "trigger" );
		var bite = CrowbarWeapon.TraceMelee( aim, trace, out _ );
		if ( !bite.Hit || bite.GameObject?.GetComponentInParent<IDamageable>() is not Component target ||
			target.GameObject != Anchor ) return;

		_nextBite = 0.5f;
		var amount = WeaponDamage.ForTarget( owner.GameObject, target.GameObject, Damage, 50 );
		var damage = new DamageInfo { Attacker = owner.GameObject, Weapon = Weapon.GameObject, Damage = amount, Origin = aim.Position, Position = bite.EndPosition };
		damage.Tags.Add( "club" );
		damage.Tags.Add( "alwaysgib" );
		((IDamageable)target).OnDamage( damage );
		ModelMount?.NpcAudio.Emit( $"barnacle/bcl_chew{Game.Random.Int( 1, 3 )}.wav", bite.EndPosition );
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || !Weapon.IsValid() ) return;
		if ( !_line.IsValid() )
		{
			var visuals = new GameObject( GameObject, true, "Barnacle tongue" ) { NetworkMode = NetworkMode.Never };
			_line = visuals.AddComponent<LineRenderer>();
			_line.UseVectorPoints = true;
			_line.VectorPoints = [WorldPosition, WorldPosition];
			_line.Width = 2;
			_line.Opaque = _line.CastShadows = false;
			_line.Texturing = TrailTextureConfig.Default with { Material = ModelMount?.GetTrailMaterial( "tongue" ), WorldSpace = true, UnitsPerTexture = 32 };
		}
		_line.VectorPoints[0] = Weapon.GetMuzzleTransform().Position;
		_line.VectorPoints[1] = WorldPosition;
	}

	protected override void OnDestroy()
	{
		if ( _pulledBody.IsValid() && _pulledBody.GravityScale == 0 ) _pulledBody.GravityScale = _savedGravity;
		base.OnDestroy();
	}
}
