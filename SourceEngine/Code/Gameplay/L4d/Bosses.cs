using Sandbox.Npcs;

namespace Source1.L4d;

[Title( "L4D Tank" ), Category( "Left 4 Dead" )]
public sealed class Tank : SpecialInfected
{
	protected override void OnStart()
	{
		base.OnStart();
		if ( !Networking.IsHost ) return;
		if ( Health == 4000 && MaxHealth == 4000 )
			MaxHealth = Health = Skill switch { 0 => 3000, 1 => 4000, _ => 8000 };
		if ( AttackDamage == 24 ) AttackDamage = Skill switch { 2 => 33, 3 => 100, _ => 24 };
	}

	private protected override bool Shoved( Vector3 away, bool forward ) => true;
	private protected override (string Idle, string Walk, string Run) LocomotionClips( ModelSequences sequences )
	{
		var clips = base.LocomotionClips( sequences );
		AttackDelay = 0.5f; // tank_windup_time
		return clips;
	}

	// Sweep a fist through loose props, applying tank_swing_physics_prop_force to them.
	private protected override float MeleeForceScale => 4;
	private protected override float StrikeReach( string hitEvent ) => 56;

	// Sweep a 15-unit fist across the forward half-circle over tank_swing_duration.
	// Subdivide long frames so a moving victim cannot slip between two samples.
	readonly HashSet<GameObject> _struck = [];
	TimeSince _swingTime;
	Rotation _swingFacing;
	int _sample = -1;

	internal void InterruptSwing()
	{
		_sample = -1;
		_struck.Clear();
		GetComponent<RockThrow>()?.Cancel( shoved: false );
	}

	internal override void MeleeHullAttack( GameObject target, string hitEvent )
	{
		_swingTime = 0;
		_swingFacing = WorldRotation;
		_sample = 0;
		_struck.Clear();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || _sample < 0 || !IsValid ) return;
		if ( !NpcConVars.Enabled || NpcConVars.NoTarget || Health <= 0 )
		{
			_sample = -1;
			return;
		}
		var center = CombatNpc.Body( GameObject ).Center;
		var end = (int)System.MathF.Min( 18, _swingTime * 90 );
		while ( _sample <= end )
		{
			var direction = _swingFacing * Rotation.FromYaw( 90 - _sample++ * 10 ) * Vector3.Forward;
			var tr = Scene.Trace.Ray( center, center + direction * StrikeReach( null ) )
				.Radius( MeleeHullHalfSize.x ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
			if ( !tr.Hit || !tr.GameObject.IsValid() ) continue;
			var victim = tr.GameObject.GetComponentInParent<PlayerController>()?.GameObject ??
				tr.GameObject.GetComponentInParent<BaseNpc>()?.GameObject;
			if ( victim.IsValid() )
			{
				if ( GetDisposition( victim ) != Disposition.Hostile || !_struck.Add( victim ) ) continue;
				Damage( victim, center, tr.HitPosition, DamageTags.Melee, AttackDamage );
				if ( victim.IsValid() && Npcs.IsPlayer( victim ) )
					KnockbackPlayer( victim, _swingFacing.Forward * 600 + Vector3.Up * 350 );
			}
			else if ( tr.GameObject.GetComponentInParent<Prop>() is { } prop && _struck.Add( prop.GameObject ) )
			{
				var impulse = (_swingFacing.Forward + Vector3.Up * 0.3f) * (DamageForce.FromDamage( AttackDamage ) * MeleeForceScale);
				HitMeleeProp( prop.GameObject, tr.HitPosition, impulse, AttackDamage );
			}
		}
		if ( _sample <= 18 ) return;
		_sample = -1;
		MeleeSound( _struck.Count > 0 );
		AttackInterval = _struck.Count == 0 ? 1 : 1.5f;
		_struck.Clear();
	}
}

public sealed class RockThrow : InfectedVolley
{
	// tank_rock_overhead_percent defaults to 100. Older models only have ACT_HULK_THROW.
	protected override string Activity => "ACT_TANK_OVERHEAD_THROW";
	protected override string FallbackActivity => "ACT_HULK_THROW";
	const string Debris = "models/props_debris/concrete_chunk01a.mdl";
	GameObject _held;
	float _pickup, _release;
	protected override void OnConfigure( Model model, ModelSequences sequences )
	{
		base.OnConfigure( model, sequences );
		var events = sequences.Get( Clip )?.Events;
		var hit = events?.FirstOrDefault( e => e.Name == "AE_ATTACK_HIT" );
		var end = events?.FirstOrDefault( e => e.Name == "AE_ATTACK_END" );
		var duration = Duration( Clip, 3 );
		// In Throw_02 the hands are at the ground at HIT and swing forward at END.
		_pickup = duration * (hit?.Cycle ?? 0.33f);
		_release = end is not null && end.Cycle * duration > _pickup ? end.Cycle * duration : _pickup;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer ) return;
		if ( !Npc.IsValid() || !Npc.Renderer.IsValid() || Animation is null || Elapsed < _pickup || Elapsed >= _release )
		{
			DropVisual();
			return;
		}
		var body = Npc.Renderer;
		if ( !body.TryGetBoneTransform( "ValveBiped.Bip01_L_Hand", out var left ) ||
			!body.TryGetBoneTransform( "ValveBiped.Bip01_R_Hand", out var right ) ) return;
		if ( !_held.IsValid() )
		{
			_held = new GameObject( GameObject, false, "Held rock" ) { NetworkMode = NetworkMode.Never };
			var renderer = _held.AddComponent<SkinnedModelRenderer>();
			var loader = _held.AddComponent<MountedModel>();
			loader.Renderer = renderer;
			loader.MountName = MountContent.Of( GameObject );
			loader.ModelPath = Debris;
			_held.Enabled = true;
		}
		_held.WorldPosition = (left.Position + right.Position) * 0.5f;
		_held.WorldRotation = WorldRotation;
	}

	protected override void OnDisabled() => DropVisual();

	void DropVisual()
	{
		if ( _held.IsValid() ) _held.Destroy();
		_held = null;
	}
	protected override string Cue => "HulkZombie.Throw.Pickup";
	protected override float Minimum => 250;
	protected override float ProjectileRadius => TankRock.Size;
	protected override float ProjectileSpeed => 800;
	protected override float ProjectileGravity => TankRock.Drop;

	protected override float Reach => 1600;
	protected override float Windup => _release;
	protected override float Cooldown => 8;

	protected override Vector3 AimAt( GameObject target, Vector3 from )
	{
		var aim = base.AimAt( target, from );
		var velocity = target.GetComponent<PlayerController>()?.Velocity ?? Vector3.Zero;
		return aim + velocity * (0.5f * from.Distance( aim ) / 800);
	}

	protected override void Fire( Vector3 from, Vector3 aim )
	{
		PlaySound( "HulkZombie.Throw" );
		Projectile.Spawn<TankRock>( GameObject, MountContent.Of( GameObject ), from, BallisticVelocity( aim - from, ProjectileSpeed, ProjectileGravity ),
			Npc.AttackDamage, 0, Debris, "tank_rock_throw_rock" );
	}
}

[Hide]
public sealed class TankRock : Projectile, Component.IDamageable
{
	internal const float Drop = 400;
	protected override float Gravity => Drop;
	internal const float Size = 12;
	protected override float TraceRadius => Size;
	float _remaining = 50; // z_tank_throw_health

	protected override void OnStart()
	{
		base.OnStart();
		var hit = GetOrAddComponent<ManualHitbox>( false );
		hit.Shape = ManualHitbox.HitboxShape.Sphere;
		hit.Radius = TraceRadius;
		hit.Enabled = true;
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || _remaining <= 0 || damage.Damage <= 0 ) return;
		_remaining -= damage.Damage;
		if ( _remaining > 0 ) return;
		Impact( WorldPosition, MountName );
		GameObject.Destroy();
	}

	protected override void Hit( SceneTraceResult tr )
	{
		Impact( WorldPosition, MountName );
		if ( tr.GameObject.IsValid() )
		{
			var info = new DamageInfo( Damage, Attacker.IsValid() ? Attacker : GameObject, GameObject )
			{
				Position = WorldPosition,
				Origin = WorldPosition - Velocity.Normal * 16,
				Impulse = Velocity * 20
			};
			info.Tags.Add( "crush" );
			tr.GameObject.GetComponentInParent<IDamageable>()?.OnDamage( info );
			if ( tr.GameObject.IsValid() && tr.GameObject.GetComponentInParent<PlayerController>() is { } player )
				CreatureNpc.KnockbackPlayer( player.GameObject, Velocity.Normal.WithZ( 0.5f ) * 400 );
		}
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Impact( Vector3 at, string mount )
	{
		if ( Application.IsHeadless ) return;
		MountedEffects.Spawn( "tank_rock_throw_impact", new Transform( at ), mount );
		if ( Sounds.Sound( "HulkZombie.ThrownProjectileHit", mount ) is { } sound ) Sound.Play( sound, at );
	}
}

[Title( "L4D Witch" ), Category( "Left 4 Dead" )]
public sealed class Witch : SpecialInfected
{
	private protected override (string Idle, string Walk, string Run) LocomotionClips( ModelSequences sequences )
	{
		var clips = base.LocomotionClips( sequences );
		return (sequences.FindActivity( "ACT_TERROR_WITCH_IDLE", clips.Idle ), clips.Walk, sequences.FindActivity( "ACT_TERROR_RUN_INTENSE", clips.Run ));
	}

	protected override GameObject SelectCombatTarget() => GetComponent<WitchRage>()?.Prey();

	private protected override bool Shoved( Vector3 away, bool forward ) => true;
}

/// <summary>Proximity builds anger. Once startled she remembers the responsible survivor even out of sight.</summary>
public sealed class WitchRage : CreatureBehaviour, INpcPart
{
	enum Phase { Crying, Warning, Angry, Standing, Chasing, Fleeing }
	[Sync( SyncFlags.FromHost )] Phase State { get; set; }
	TimeSince _since, _hidden;
	TimeUntil _nextEscape;
	string _upright;
	float _anger;
	GameObject _prey;
	string _warning, _angry, _stand, _retreat;

	protected override void OnConfigure( Model model, ModelSequences sequences )
	{
		_upright = sequences.FindActivity( "ACT_IDLE" );
		_warning = sequences.FindActivity( "ACT_TERROR_WITCH_ANGRY" );
		_angry = sequences.FindActivity( "ACT_TERROR_WITCH_ANGRY_HIGH" );
		_stand = sequences.FindActivity( "ACT_TERROR_WITCH_STAND" );
		_retreat = sequences.FindActivity( "ACT_TERROR_WITCH_RETREAT" );
	}

	public override IEnumerable<(string Name, bool Loop)> AnimationChoices =>
		[(_warning, true), (_angry, true), (_stand, false), (_retreat, true),
		 (_upright, true)];

	public override string TranslateActivity( string activity ) => activity switch
	{
		"ACT_IDLE" when State == Phase.Chasing => _upright,
		_ => null
	};

	public override string Animation => State switch
	{
		Phase.Warning => _warning,
		Phase.Angry => _angry,
		Phase.Standing => _stand,
		Phase.Fleeing => _retreat,
		_ => null
	};

	internal GameObject Prey() => State == Phase.Chasing && Living( _prey ) ? _prey : null;

	static bool Living( GameObject target ) => target.IsValid() && Npcs.HealthOf( target ) is { Health: > 0 }
		&& !(NpcConVars.NoTarget && Npcs.IsPlayer( target ));

	void INpcPart.OnNpcDamaging( Component.IDamageable.DamageEvent damage ) => Provoke( damage.DamageInfo.Attacker );

	internal void Provoke( GameObject victim )
	{
		if ( Living( victim ) && Npc.GetDisposition( victim ) == Disposition.Hostile ) Startle( victim );
	}

	void Startle( GameObject victim )
	{
		if ( State is Phase.Standing or Phase.Chasing or Phase.Fleeing ) return;
		Npc.Movement?.Stop();
		_prey = victim;
		_since = 0;
		State = Phase.Standing;
		PlaySound( "WitchZombie.Surprised" );
	}

	bool Sees( PlayerController player )
	{
		var tr = Scene.Trace.Ray( WorldPosition + Vector3.Up * 32, player.EyePosition )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "npc", "player", "playercontroller" ).Run();
		return !tr.Hit || tr.GameObject?.Root == player.GameObject.Root;
	}

	public override bool Think( GameObject target )
	{
		if ( State == Phase.Fleeing )
		{
			var survivors = ((Witch)Npc).Survivors().ToArray();
			if ( survivors.Any( p => Sees( p ) ) ) _hidden = 0;
			if ( _since >= 10 && (_hidden >= 10 || survivors.All( p => p.WorldPosition.Distance( WorldPosition ) > 1000 )) )
			{
				GameObject.Destroy();
				return true;
			}
			if ( _nextEscape <= 0 && Npc.Movement?.MoveTarget is null )
			{
				_nextEscape = 2;
				var escape = ((Witch)Npc).Cover( 2000, allowOpen: true, minimum: 750 ) ?? ((Witch)Npc).Cover( 750, allowOpen: true );
				if ( escape.HasValue ) Npc.Movement?.MoveTo( escape.Value, 16, 300 );
			}
			return true;
		}
		if ( State == Phase.Standing )
		{
			if ( _since >= Duration( _stand, 0.8f ) ) State = Phase.Chasing;
			return true;
		}
		if ( State == Phase.Chasing )
		{
			if ( target.IsValid() ) return false;
			State = Phase.Fleeing;
			_since = 0;
			PlaySound( "WitchZombie.RetreatHorror" );
			Npc.Movement?.Stop();
			_hidden = 0;
			_nextEscape = 0;
			return true;
		}

		Npc.Movement?.Stop();

		var closest = NpcConVars.NoTarget ? null : ((Witch)Npc).Survivors()
			.Where( p => p.WorldPosition.Distance( WorldPosition ) < 300 && Sees( p ) )
			.MinBy( p => p.WorldPosition.DistanceSquared( WorldPosition ) );
		if ( closest.IsValid() )
		{
			var distance = closest.WorldPosition.Distance( WorldPosition );
			// z_witch_anger_rate, z_witch_personal_space and the five second rage ramp.
			_anger += Time.Delta * (distance < 100 ? 0.4f : 0.2f);
			if ( distance < 40 || _anger >= 1 )
			{
				Startle( closest.GameObject );
				return true;
			}
		}
		else _anger = System.MathF.Max( 0, _anger - Time.Delta * 0.05f );
		var next = _anger >= 0.65f ? Phase.Angry : _anger > 0 ? Phase.Warning : Phase.Crying;
		if ( next != State ) PlaySound( next == Phase.Angry ? "WitchZombie.GrowlHigh" : next == Phase.Warning ? "WitchZombie.GrowlLow" : "WitchZombie.Despair" );
		State = next;
		return true;
	}
}
