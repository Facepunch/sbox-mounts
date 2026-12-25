using Sandbox.Npcs;

namespace Source1.L4d;

/// <summary>Stop, telegraph the attack, then commit to a direction. The projectile can miss after release.</summary>
public abstract class InfectedVolley : CreatureBehaviour
{
	protected abstract string Activity { get; }
	protected virtual string FallbackActivity => null;
	protected abstract string Cue { get; }
	protected abstract float Reach { get; }
	protected abstract float Cooldown { get; }
	protected virtual float Minimum => 0;
	protected virtual float ProjectileRadius => 0;
	protected virtual float ProjectileSpeed => 0;
	protected virtual float ProjectileGravity => 0;
	protected virtual float Windup => 0.45f;
	protected virtual float ActiveDuration => 0;
	protected virtual void Sustain( Vector3 from ) { }
	protected virtual GameObject PickTarget( GameObject target, Vector3 from ) => target;
	protected virtual Vector3 AimAt( GameObject target, Vector3 from ) => Npcs.CapturePoint( target );
	protected abstract void Fire( Vector3 from, Vector3 aim );

	protected string Clip { get; private set; }
	string _gesture;
	GameObject _target;
	TimeUntil _ready, _repath, _nextLook, _reviewCover;
	Vector3? _cover;
	[Sync( SyncFlags.FromHost )] bool WindingUp { get; set; }
	[Sync( SyncFlags.FromHost )] TimeSince Started { get; set; }
	protected float Elapsed => Started;
	public override string Animation => WindingUp ? Clip : null;
	public override IEnumerable<(string Name, bool Loop)> AnimationChoices => [(Clip, false)];
	public override IEnumerable<string> GestureChoices => [_gesture];

	protected override void OnConfigure( Model model, ModelSequences sequences )
	{
		Clip = sequences.FindActivity( Activity );
		if ( Clip is null && FallbackActivity is not null ) Clip = sequences.FindActivity( FallbackActivity );
		// The Boomer vomits with an additive upper-body sequence.
		_gesture = Clip is null ? sequences.FindGesture( Activity ) : null;
	}

	internal void Cancel( bool shoved = true )
	{
		if ( !WindingUp ) return;
		WindingUp = false;
		if ( _target is not null ) _ready = shoved ? Cooldown : 1;
		_target = null;
		_cover = null;
	}

	protected virtual bool Clear( Vector3 from, GameObject target )
	{
		var sight = Scene.Trace.Ray( from, Npcs.CapturePoint( target ) )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "projectile" ).Run();
		if ( sight.Hit && sight.GameObject?.Root != target.Root ) return false;
		if ( ProjectileSpeed <= 0 ) return true;

		// Test the same ballistic path used at launch. A straight trace can
		// miss a low ceiling or reject a clear arc over a railing.
		var delta = AimAt( target, from ) - from;
		var time = System.MathF.Max( delta.Length / ProjectileSpeed, 0.05f );
		var velocity = BallisticVelocity( delta, ProjectileSpeed, ProjectileGravity );
		var steps = (int)System.MathF.Ceiling( time * 8 );
		var previous = from;
		for ( var i = 1; i <= steps; i++ )
		{
			var t = time * i / steps;
			var point = from + velocity * t + Vector3.Down * (0.5f * ProjectileGravity * t * t);
			var hit = Scene.Trace.Ray( previous, point ).Radius( ProjectileRadius )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "projectile", "playerclip" ).Run();
			if ( hit.Hit ) return hit.GameObject?.Root == target.Root;
			previous = point;
		}
		return true;
	}

	protected bool InRange( GameObject target )
	{
		var range = SpecialInfected.Range( WorldPosition, target );
		return range >= Minimum && range <= Reach;
	}

	protected GameObject[] ViableTargets( Vector3 from ) => ((SpecialInfected)Npc).Survivors()
		.Select( p => p.GameObject ).Where( p => InRange( p ) && Clear( from, p ) ).ToArray();

	public override bool Think( GameObject target )
	{
		var from = WorldPosition + Vector3.Up * Npc.EyeHeight;
		if ( !WindingUp )
		{
			if ( !target.IsValid() || !Npc.IsOnGround ) return false;
			var distance = SpecialInfected.Range( WorldPosition, target );
			if ( _ready > 0 )
			{
				// Retreat while recharging, but claw a survivor who corners us.
				if ( Npc is not (Boomer or Spitter) || distance <= SpecialInfected.ClawRange ) return false;
				if ( _reviewCover <= 0 )
				{
					_reviewCover = 1;
					// Don't keep running toward a hiding place a survivor has occupied.
					if ( !_cover.HasValue || ((SpecialInfected)Npc).Survivors().Any( p => p.WorldPosition.Distance( _cover.Value ) < 180 ) )
						_cover = ((SpecialInfected)Npc).Cover( 750, allowOpen: true );
				}
				if ( _cover is not { } spot ) return false;
				if ( WorldPosition.Distance( spot ) < 32 ) Npc.Movement?.Stop();
				else if ( _repath <= 0 )
				{
					_repath = 0.4f;
					Npc.Movement?.MoveTo( spot, 16, Npc.PaceFor( true ) );
				}
				return true;
			}
			if ( _nextLook > 0 ) return false;
			target = PickTarget( target, from );
			if ( !target.IsValid() || !InRange( target ) || !Clear( from, target ) )
			{
				_nextLook = 0.1f;
				return false;
			}
			_target = target;
			Npc.Movement?.Stop();
			PlaySound( Cue );
			PlayGesture( _gesture );
			Started = 0;
			WindingUp = true;
		}

		if ( _target is not null )
		{
			if ( !_target.IsValid() || Npcs.HealthOf( _target ) is not { Health: > 0 } || !target.IsValid() )
			{
				Cancel( shoved: false );
				return false;
			}
			var aim = AimAt( _target, from );
			var direction = (aim - from).WithZ( 0 );
			if ( direction.Length > 1 ) WorldRotation = Rotation.LookAt( direction );
			if ( Started < Windup ) return true;
			// Cover can change during the windup. Don't spend a full recharge
			// firing into a closed door or tracking a survivor through a wall.
			if ( !Clear( from, _target ) )
			{
				Cancel( shoved: false );
				return false;
			}
			Fire( from, aim );
			_ready = Cooldown;
			_cover = null;
			_reviewCover = 0;
			_target = null;
		}
		else if ( Started < Windup + ActiveDuration ) Sustain( from );
		if ( Started >= Windup + ActiveDuration && Started >= Duration( Clip ?? _gesture, Windup + 0.4f ) ) WindingUp = false;
		return WindingUp;
	}

	protected static Vector3 BallisticVelocity( Vector3 delta, float speed, float gravity )
	{
		var time = System.MathF.Max( delta.Length / speed, 0.05f );
		return delta / time + Vector3.Up * (gravity * time * 0.5f);
	}
}

[Title( "L4D Boomer" ), Category( "Left 4 Dead" )]
public sealed class Boomer : SpecialInfected
{
	private protected override bool Shoved( Vector3 away, bool forward )
	{
		GetComponent<BileSpray>()?.Cancel();
		return false;
	}
}

public sealed class BileSpray : InfectedVolley, INpcPart
{
	protected override string Activity => "ACT_SECONDARYATTACK";
	protected override string Cue => "BoomerZombie.Warn";
	protected override float Reach => 300;
	protected override float Cooldown => 30;
	protected override float Windup => SpecialInfected.Skill switch { 0 => 2, 1 => 1, _ => 0 };
	protected override float ActiveDuration => 1.5f;
	Vector3 _spray;
	readonly HashSet<GameObject> _coated = [];

	const float ConeDot = 0.85f;

	protected override GameObject PickTarget( GameObject target, Vector3 from )
	{
		var visible = ViableTargets( from );
		// Prefer a direction that catches more uncoated survivors. Preserve
		// the current chase when two directions cover the same group.
		return visible.OrderByDescending( candidate =>
		{
			var axis = (Npcs.CapturePoint( candidate ) - from).Normal;
			return visible.Count( p => !Bile.Coated( p ) && (Npcs.CapturePoint( p ) - from).Normal.Dot( axis ) >= ConeDot );
		} ).ThenByDescending( p => p == target ).FirstOrDefault() ?? target;
	}

	// Bile can coat several survivors in the same stream. Test solid cover
	// without letting another survivor's movement hull occlude the splash.
	protected override bool Clear( Vector3 from, GameObject target ) =>
		!Scene.Trace.Ray( from, Npcs.CapturePoint( target ) )
			.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( target )
			.WithoutTags( "trigger", "player", "playercontroller", "ragdoll" ).Run().Hit;

	// z_vomit_velocity and z_vomit_maxdamagedist. A distant survivor can
	// step out of the stream between release and first contact.
	protected override void Sustain( Vector3 from ) =>
		Splash( from, _spray, System.MathF.Min( 350, (Elapsed - Windup) * 1700 ), false );

	protected override void Fire( Vector3 from, Vector3 aim )
	{
		PlaySound( "Vomit.Use" );
		_spray = (aim - from).Normal;
		_coated.Clear();
		Splash( from, _spray, 0 );
	}

	void INpcPart.OnNpcDeath( Component.IDamageable.DeathEvent death )
	{
		var center = WorldPosition + Vector3.Up * 36;
		Splash( center, Vector3.Zero, 200 );
		foreach ( var other in Scene.GetAllComponents<SpecialInfected>().ToArray() )
		{
			if ( !other.IsValid() || other.GameObject == GameObject || other.Health <= 0 || other is Witch ) continue;
			var to = CombatNpc.Body( other.GameObject ).Center;
			if ( center.Distance( to ) > 200 ) continue;
			var wall = Scene.Trace.Ray( center, to ).IgnoreGameObjectHierarchy( GameObject )
				.IgnoreGameObjectHierarchy( other.GameObject ).WithoutTags( "trigger", "npc", "player", "playercontroller", "ragdoll" ).Run();
			if ( !wall.Hit ) other.Stagger( (to - center).WithZ( 0 ).Normal, true );
		}
	}

	void Splash( Vector3 from, Vector3 direction, float radius, bool show = true )
	{
		var burst = direction == Vector3.Zero;
		var mount = MountContent.Of( GameObject );
		if ( show ) Show( from, burst ? WorldRotation : Rotation.LookAt( direction ), mount, burst );
		if ( NpcConVars.NoTarget ) return;
		var any = false;
		foreach ( var player in ((SpecialInfected)Npc).Survivors() )
		{
			var victim = player.GameObject;
			if ( !burst && _coated.Contains( victim ) ) continue;
			var delta = Npcs.CapturePoint( victim ) - from;
			if ( delta.Length > radius || !burst && delta.Normal.Dot( direction ) < ConeDot || !Clear( from, victim ) ) continue;
			if ( !burst ) _coated.Add( victim );
			Bile.Apply( victim, mount );
			if ( burst )
			{
				var strength = System.Math.Clamp( (200 - delta.Length) / (200 - 130), 0, 1 );
				CreatureNpc.KnockbackPlayer( victim, delta.Normal.WithZ( 0.4f ) * (300 * strength) );
			}
			any = true;
		}
		if ( !any ) return;
		foreach ( var director in Scene.GetAllComponents<HordeDirector>() )
			if ( director.MountName == mount && !director.Horde ) director.StartMob();
		foreach ( var common in Scene.GetAllComponents<InfectedState>() ) common.Alert();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Show( Vector3 origin, Rotation rotation, string mount, bool burst )
	{
		if ( !Application.IsHeadless ) MountedEffects.Spawn( burst ? "boomer_explode" : "boomer_vomit", new Transform( origin, rotation ), mount );
	}
}

[Hide]
public sealed class Bile : Component
{
	[Sync( SyncFlags.FromHost )] TimeUntil Expires { get; set; }
	[Sync( SyncFlags.FromHost )] string Mount { get; set; }
	GameObject _effect, _screen;

	internal static void Apply( GameObject victim, string mount )
	{
		var bile = victim.GetComponent<Bile>();
		var first = !bile.IsValid();
		if ( first ) bile = victim.AddComponent<Bile>();
		bile.Mount = mount;
		bile.Expires = 20;
		if ( first ) victim.Network.Refresh( bile );
	}

	internal static bool Coated( GameObject victim ) => victim.GetComponent<Bile>() is { } bile && bile.Expires > 0;

	internal static GameObject CoatedTarget( CommonInfected npc ) => NpcConVars.NoTarget ? null :
		npc.Scene.GetAllComponents<Bile>().Where( b => b.Expires > 0 && Npcs.HealthOf( b.GameObject ) is { Health: > 0 }
			&& npc.GetDisposition( b.GameObject ) == Disposition.Hostile )
			.MinBy( b => b.WorldPosition.DistanceSquared( npc.WorldPosition ) )?.GameObject;

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && Expires > 0 && Npcs.HealthOf( GameObject ) is not { Health: > 0 } ) Expires = 0;
		if ( Application.IsHeadless ) return;
		if ( Expires <= 0 ) { Clear(); return; }
		if ( !_effect.IsValid() ) _effect = MountedEffects.Attach( "boomer_vomit_survivor", GameObject, Mount );
		// The screen clears after the five-second delay and five-second fade. The scent lasts twenty.
		if ( Expires < 10 )
		{
			if ( _screen.IsValid() ) _screen.Destroy();
			return;
		}
		if ( !IsProxy && !_screen.IsValid() && Scene.Camera is { } camera )
			_screen = MountedEffects.Attach( "boomer_vomit_screeneffect", camera.GameObject, Mount, new Transform( Vector3.Forward * 8 ) );
	}

	void Clear()
	{
		if ( _effect.IsValid() ) _effect.Destroy();
		if ( _screen.IsValid() ) _screen.Destroy();
	}

	protected override void OnDisabled() => Clear();
}

[Title( "L4D2 Spitter" ), Category( "Left 4 Dead" )]
public sealed class Spitter : SpecialInfected
{
	private protected override bool Shoved( Vector3 away, bool forward )
	{
		GetComponent<AcidSpit>()?.Cancel();
		return false;
	}
}

public sealed class AcidSpit : InfectedVolley, INpcPart
{
	protected override string Activity => "ACT_TERROR_SPITTER_SPIT";
	protected override string Cue => "SpitterZombie.Spit";
	protected override float Reach => 850;
	protected override float ProjectileRadius => 3;
	protected override float ProjectileSpeed => 900;
	protected override float ProjectileGravity => AcidGlob.Drop;
	protected override float Windup => 0.3f;
	protected override float Cooldown => 20;

	// Acid is most effective under a pinned survivor. Check the projectile hull
	// before committing so a blocked victim never displaces a clear shot.
	protected override GameObject PickTarget( GameObject target, Vector3 from )
	{
		var visible = ViableTargets( from );
		return visible.OrderByDescending( p => SpecialInfected.IsHeld( p ) || L4d2.SurvivorDown.IsDown( p ) )
			.ThenByDescending( p => visible.Count( other => other.WorldPosition.Distance( p.WorldPosition ) <= 120 ) )
			.ThenByDescending( p => p == target ).FirstOrDefault() ?? target;
	}

	protected override void Fire( Vector3 from, Vector3 aim ) =>
		Projectile.Spawn<AcidGlob>( GameObject, MountContent.Of( GameObject ), from, BallisticVelocity( aim - from, ProjectileSpeed, ProjectileGravity ), 0, 0, null );

	void INpcPart.OnNpcDeath( Component.IDamageable.DeathEvent death ) =>
		SpillAcid();

	void SpillAcid()
	{
		var origin = WorldPosition + Vector3.Up;
		if ( !SourceWaterMap.IsUnderwater( Scene, origin ) )
			AcidPool.Spawn<DeathAcidPool>( origin, GameObject, MountContent.Of( GameObject ) );
	}
}

[Hide]
public sealed class AcidGlob : Projectile
{
	internal const float Drop = 400;
	protected override float Gravity => Drop;
	TimeUntil _detonate;
	bool _landed;

	protected override bool Simulate()
	{
		if ( !_landed ) return true;
		if ( _detonate <= 0 )
		{
			AcidPool.Spawn<AcidPool>( WorldPosition, Attacker, MountName );
			GameObject.Destroy();
		}
		return false;
	}

	protected override void OnStart()
	{
		base.OnStart();
		if ( !Application.IsHeadless ) MountedEffects.Attach( "spitter_projectile", GameObject, MountName );
	}

	protected override void Hit( SceneTraceResult tr )
	{
		var floor = Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Down * 512 )
			.WithoutTags( "trigger", "player", "playercontroller", "npc", "projectile", "ragdoll" ).Run();
		if ( !floor.Hit || floor.Normal.z <= 0.5f || SourceWaterMap.IsUnderwater( Scene, floor.EndPosition ) )
		{
			GameObject.Destroy();
			return;
		}
		WorldPosition = floor.EndPosition + Vector3.Up;
		_landed = true;
		_detonate = 0.1f;
	}
}
