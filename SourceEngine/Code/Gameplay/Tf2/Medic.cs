using System;
using Sandbox.Npcs;

namespace Source1.Tf2;

/// <summary>
/// The Medic's Syringe Gun, from tf_weapon_syringegun_medic: 40 syringes, 150 spare, 10 a second. Syringes fly at 1000
/// units a second under 30% gravity with 1.5 degrees of random spread.
/// </summary>
[Title( "Syringe Gun" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2SyringeGun : ProjectileWeapon
{
	internal static readonly Tf2WeaponProfile Profile = Tf2WeaponProfile.For( "tf_weapon_syringegun" );
	bool _reserveGiven;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2SyringeGun>( 0, "syringegun_medic", "Syringe Gun", "models/weapons/w_models/w_syringegun.mdl",
			"models/weapons/v_models/v_syringegun_medic.mdl", w =>
			{
				w.DisplayName = "Syringe Gun";
				w.HoldType = "smg";
				w.PrimaryAmmoType = Tf2Gun.Ammo( "tf_weapon_syringegun_medic" );
				w.ClipMaxSize = 40;
				w.ReloadTime = 1.305f;
				w.PrimaryDelay = 0.1f;
				w.PrimaryAutomatic = true;
				w.ProjectileDamage = 10;
				w.ExplosionRadius = 0;
				w.UsableByNpcs = false;
			}, v => { v.ReplaceHands = false; v.FieldOfView = 54; } );

	public override void DrawCrosshair( Painter painter, Vector2 center ) => Tf2Hud.Crosshair( this, painter, center, Scene.Camera.ScreenRect.Height );

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		base.OnAdded( inventory );
		if ( Sounds.Sound( "Weapon_SyringeGun.Single", "tf2", false ) is { } sound ) AttackSound = sound;
		if ( _reserveGiven || WasDropped || PrimaryAmmoType is null ) return;
		_reserveGiven = true;
		inventory.GiveAmmo( PrimaryAmmoType, 150 );
	}

	protected override (Vector3 Origin, Vector3 Velocity) LaunchTransform( Vector3 eye, Vector3 forward, Vector3 inherited, ThrowStyle style )
	{
		var angles = Rotation.LookAt( forward ).Angles();
		angles.pitch += Game.Random.Float( -1.5f, 1.5f );
		angles.yaw += Game.Random.Float( -1.5f, 1.5f );
		var aim = angles.ToRotation();
		// TF2's nail offset: 16 forward, 6 right, 8 down of the eyes.
		var origin = eye + Rotation.LookAt( forward ) * new Vector3( 16, -6, -8 );
		return (origin, aim.Forward * 1000);
	}

	protected override Projectile SpawnProjectile( GameObject attacker, Vector3 origin, Vector3 velocity, float damage, float radius )
	{
		var player = attacker?.GetComponentInParent<PlayerController>();
		var blue = player.IsValid() && Tf2Teams.HasTeam( player ) && Tf2Teams.IsBlue( player );
		var crit = Tf2Damage.RollCrit( attacker, Profile );
		var trail = crit != Tf2Crit.None ? (blue ? "nailtrails_medic_blue_crit" : "nailtrails_medic_red_crit") : (blue ? "nailtrails_medic_blue" : "nailtrails_medic_red");
		var syringe = Projectile.Spawn<Tf2Syringe>( attacker, "tf2", origin, velocity, damage, 0, "models/weapons/w_models/w_syringe_proj.mdl", trail, this );
		syringe.Crit = crit;
		return syringe;
	}
}

/// <summary>A syringe: 10 damage with TF2's distance ramp-up and falloff, gone on its first hit.</summary>
public sealed class Tf2Syringe : Projectile
{
	[Sync( SyncFlags.FromHost )] public Tf2Crit Crit { get; set; }
	bool _hit;

	protected override float Gravity => 0.3f * 800;
	protected override float Lifetime => 5;
	protected override float TraceRadius => 1;

	protected override void Hit( SceneTraceResult tr )
	{
		if ( _hit ) return;
		_hit = true;
		if ( !tr.HasTag( "source1_sky" ) && Tf2Blast.IsCharacter( tr.GameObject ) && !Tf2Medigun.IsTeammate( Attacker, tr.GameObject ) )
		{
			var distance = Attacker.IsValid() ? Attacker.WorldPosition.Distance( tr.HitPosition ) : 512;
			Damage = Tf2Damage.Scale( 10, distance, Tf2SyringeGun.Profile, Crit );
			if ( DamageVictim( tr, Tf2Damage.Tags( Crit ) ) ) Tf2Damage.RecordDamage( Attacker, Damage, Crit );
			if ( Crit != Tf2Crit.None ) Tf2Damage.CritEffect( tr.HitPosition, Crit == Tf2Crit.Mini );
		}
		GameObject.Destroy();
	}
}

/// <summary>
/// The Medic's Medi Gun, from tf_weapon_medigun. Holding fire locks a healing beam onto a teammate within 450 units, kept
/// to 540 while they stay in sight. It heals 24 a second, rising to 72 once the patient has gone 10 to 15 seconds
/// without being hurt, and overheals to 150% of their maximum. Healing builds ÜberCharge over 40 seconds (half as fast on
/// a patient who is nearly fully overhealed); the secondary attack releases it, making the Medic and the patient
/// invulnerable for 8 seconds.
/// </summary>
[Title( "Medi Gun" )]
[Category( "Team Fortress 2" )]
public class Tf2Medigun : Weapon
{
	public const float Range = 450, StickRange = Range * 1.2f, HealRate = 24, ChargeTime = 40, ReleaseTime = 8;

	[Sync( SyncFlags.FromHost )] public GameObject HealTarget { get; private set; }
	[Sync( SyncFlags.FromHost )] public float ChargeLevel { get; protected set; }

	/// <summary>Adds ÜberCharge on the host, as the Ubersaw's hits do. Nothing while a charge is being released.</summary>
	internal void AddCharge( float amount )
	{
		if ( Networking.IsHost && !Releasing ) ChargeLevel = Math.Clamp( ChargeLevel + amount, 0, 1 );
	}
	[Sync( SyncFlags.FromHost )] public bool Releasing { get; protected set; }

	// What the Medic's unlocks change.
	protected virtual float ChargeRateScale => 1;
	/// <summary>Healing speed against the stock Medi Gun's.</summary>
	protected virtual float HealRateScale => 1;
	/// <summary>How far past their maximum the beam can heal a patient, as a fraction of it.</summary>
	protected virtual float OverhealLimit => Tf2Conditions.MaxBoost;
	/// <summary>Healing speed once the patient is past their maximum, against the normal rate.</summary>
	protected virtual float OverhealRateScale => 1;
	/// <summary>ÜberCharge gain on this patient: halved once they're nearly fully overhealed.</summary>
	protected virtual float ChargeScaleFor( Component.IDamageable health ) =>
		health.Health >= MathF.Floor( Tf2Conditions.MaxBuffedHealth( health ) * 0.95f ) ? 0.5f : 1;
	/// <summary>Whether the release is an ÜberCharge, with its sounds and beam, rather than another charge such as the Kritzkrieg's crits.</summary>
	protected virtual bool ReleaseIsUber => true;
	/// <summary>Whether the beam shows its charged look.</summary>
	protected virtual bool BeamCharged => Releasing && ReleaseIsUber;
	/// <summary>The beam's particle effect.</summary>
	protected virtual string BeamEffect( bool blue ) => $"medicgun_beam_{(blue ? "blue" : "red")}{(BeamCharged ? "_invun" : "")}";
	/// <summary>Keeps the charge's effect on the Medic and his patient while it's released.</summary>
	protected virtual void ApplyCharge( GameObject target ) => Tf2Conditions.Invulnerable( target );

	/// <summary>Releases the charge on the host if there's enough of it. The stock gun needs a full meter and drains it over 8 seconds.</summary>
	protected virtual void StartRelease()
	{
		if ( ChargeLevel < 1 ) return;
		Releasing = true;
		if ( ReleaseIsUber ) ConditionSound( Owner?.GameObject, "TFPlayer.InvulnerableOn" );
	}

	/// <summary>Runs every host tick while the gun is held by someone.</summary>
	protected virtual void HostTick( float dt ) { }

	/// <summary>Plays once the meter fills on the Medic's machine. Called on the host with the charge before and after.</summary>
	protected virtual void ChargeGained( float before, float after )
	{
		if ( after >= 1 && before < 1 ) ChargedSound( "WeaponMedigun.Charged" );
	}

	/// <summary>The patient the Medic holding a medigun is healing, if any: other gamemodes let a Medic keep up with them.</summary>
	public static GameObject PatientOf( PlayerController medic ) =>
		medic?.GetComponent<BaseInventoryComponent>()?.ActiveItem is Tf2Medigun gun && gun.HealTarget.IsValid() ? gun.HealTarget : null;

	bool _wantHeal;
	bool _hostWantHeal;
	float _healFraction;
	readonly MedigunBeam _beam = new();
	SoundHandle _loop;
	GameObject _loopTarget;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2Medigun>( 1, "medigun", "Medi Gun", "models/weapons/w_models/w_medigun.mdl",
			"models/weapons/v_models/v_medigun_medic.mdl", w =>
			{
				w.DisplayName = "Medi Gun";
				w.HoldType = "smg";
				w.UsesAmmo = false;
				w.UsableByNpcs = false;
			}, v => { v.ReplaceHands = false; v.FieldOfView = 54; } );

	public override bool CanPrimaryAttack() => false;
	public override bool CanSecondaryAttack() => false;
	public override void DrawCrosshair( Painter painter, Vector2 center ) => Tf2Hud.Crosshair( this, painter, center, Scene.Camera.ScreenRect.Height );

	protected override void OnControl()
	{
		if ( !HasOwner ) return;
		var want = Input.Down( "attack1" ) && !IsDeploying;
		if ( want != _wantHeal )
		{
			_wantHeal = want;
			SetHealing( want );
		}
		if ( Input.Pressed( "attack2" ) ) ReleaseCharge();
		Control();
	}

	/// <summary>Extra input on the owner's machine, such as the Vaccinator's reload key.</summary>
	protected virtual void Control() { }

	[Rpc.Host]
	void SetHealing( bool on )
	{
		_hostWantHeal = on;
		if ( !on ) HealTarget = null;
		else if ( !HealTarget.IsValid() && FindTarget() is null ) NoTargetSound();
	}

	[Rpc.Host]
	void ReleaseCharge()
	{
		if ( !Releasing ) StartRelease();
	}

	/// <summary>Whether <paramref name="target"/> is on the same TF2 team as <paramref name="attacker"/>, or is them.</summary>
	internal static bool IsTeammate( GameObject attacker, GameObject target )
	{
		var player = attacker?.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || !Tf2Teams.HasTeam( player ) ) return false;
		if ( target.GetComponentInParent<PlayerController>() == player ) return true;
		return Tf2Teams.DispositionOf( Tf2Teams.IsBlue( player ), target ) == Disposition.Friendly;
	}

	/// <summary>Whether a Medic can heal this character: a teammate, or anyone when there are no teams, as in sandbox.</summary>
	static bool CanHeal( GameObject medic, GameObject target )
	{
		var player = medic?.GetComponentInParent<PlayerController>();
		return player.IsValid() && (!Tf2Teams.HasTeam( player ) || IsTeammate( medic, target ));
	}

	/// <summary>The character a healing beam can go to under the crosshair, on the host.</summary>
	GameObject FindTarget()
	{
		if ( !Owner.IsValid() ) return null;
		var eye = Owner.EyeTransform;
		var tr = Scene.Trace.Ray( eye.Position, eye.Position + eye.Rotation.Forward * Range ).Radius( 6 )
			.IgnoreGameObjectHierarchy( Owner.GameObject ).WithoutTags( "trigger", "projectile", "debris" ).Run();
		if ( !tr.Hit || !Tf2Blast.IsCharacter( tr.GameObject ) ) return null;
		var root = PatientRoot( tr.GameObject );
		if ( root is null || !CanHeal( Owner.GameObject, root ) || Npcs.HealthOf( root ) is not { Health: > 0 } ) return null;
		return HealTarget = root;
	}

	static GameObject PatientRoot( GameObject hit ) =>
		hit.GetComponentInParent<PlayerController>()?.GameObject ?? (Npcs.HealthOf( hit ) as Component)?.GameObject
		?? (hit.GetComponentInParent<Component.IDamageable>() as Component)?.GameObject;

	internal static Vector3 CenterOf( GameObject target ) =>
		target.GetComponent<PlayerController>() is { } player ? player.WorldPosition + Vector3.Up * (player.CurrentHeight * 0.5f) : target.GetBounds().Center;

	bool KeepTarget( GameObject target )
	{
		if ( !target.IsValid() || !Owner.IsValid() || Npcs.HealthOf( target ) is not { Health: > 0 } ) return false;
		var eye = Owner.EyeTransform.Position;
		var center = CenterOf( target );
		if ( eye.Distance( center ) > StickRange ) return false;
		var sight = Scene.Trace.Ray( eye, center ).IgnoreGameObjectHierarchy( Owner.GameObject ).IgnoreGameObjectHierarchy( target )
			.WithoutTags( "trigger", "projectile", "player", "debris" ).Run();
		return !sight.Hit;
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( !Networking.IsHost ) return;
		var dt = Time.Delta;
		var active = HasOwner && IsActive;
		if ( !active ) _hostWantHeal = false;

		if ( HealTarget.IsValid() && (!_hostWantHeal || !KeepTarget( HealTarget )) ) HealTarget = null;
		if ( _hostWantHeal && !HealTarget.IsValid() ) FindTarget();

		if ( HealTarget.IsValid() ) Heal( HealTarget, dt, ref _healFraction );
		if ( active ) HostTick( dt );

		if ( Releasing )
		{
			ChargeLevel = MathF.Max( 0, ChargeLevel - dt / ReleaseTime );
			if ( Owner.IsValid() ) ApplyCharge( Owner.GameObject );
			if ( HealTarget.IsValid() ) ApplyCharge( HealTarget );
			if ( ChargeLevel <= 0 )
			{
				Releasing = false;
				if ( ReleaseIsUber ) ConditionSound( Owner?.GameObject, "TFPlayer.InvulnerableOff" );
			}
		}
		else if ( HealTarget.IsValid() && ChargeLevel < 1 )
		{
			var amount = dt / ChargeTime * ChargeRateScale;
			if ( Npcs.HealthOf( HealTarget ) is { } health ) amount *= ChargeScaleFor( health );
			var before = ChargeLevel;
			ChargeLevel = MathF.Min( 1, ChargeLevel + amount );
			ChargeGained( before, ChargeLevel );
		}
	}

	/// <summary>
	/// Heals <paramref name="target"/> for one tick on the host, keeping the fraction of a point left over in
	/// <paramref name="fraction"/>. Healing triples on a patient who has gone 10 to 15 seconds unhurt.
	/// </summary>
	protected void Heal( GameObject target, float dt, ref float fraction, float scale = 1 )
	{
		if ( Npcs.HealthOf( target ) is not { } health ) return;
		var since = Tf2Conditions.SinceDamaged( target );
		var rate = HealRate * HealRateScale * scale * float.Lerp( 1, 3, Math.Clamp( (since - 10) / 5, 0, 1 ) );
		if ( health.Health >= health.MaxHealth ) rate *= OverhealRateScale;
		var cap = Tf2Conditions.MaxBuffedHealth( health, OverhealLimit );
		if ( health.Health >= cap ) return;
		fraction += rate * dt;
		var whole = MathF.Floor( fraction );
		if ( whole < 1 ) return;
		fraction -= whole;
		health.Health = MathF.Min( cap, health.Health + whole );
		Tf2Conditions.Healed( target );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void NoTargetSound()
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( "WeaponMedigun.NoTarget", "tf2" ) is { } sound ) GameObject.PlaySound( sound );
	}

	/// <summary>A sound only the Medic holding this gun hears.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	protected void ChargedSound( string name )
	{
		if ( !Application.IsDedicatedServer && Owner.IsValid() && !Owner.IsProxy && Sounds.Sound( name, "tf2" ) is { } sound )
			GameObject.PlaySound( sound );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	protected static void ConditionSound( GameObject player, string name )
	{
		if ( !Application.IsDedicatedServer && player.IsValid() && Sounds.Sound( name, "tf2" ) is { } sound ) Sound.Play( sound, player.WorldPosition );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		var target = HasOwner && IsActive ? HealTarget : null;
		var blue = Owner.IsValid() && Tf2Teams.HasTeam( Owner ) && Tf2Teams.IsBlue( Owner );
		_beam.Update( this, target, BeamEffect( blue ) );
		UpdateLoop( target );
	}

	/// <summary>TF2's healing hum: the Medic hears HealingHealer, the patient HealingTarget, everyone else HealingWorld.</summary>
	void UpdateLoop( GameObject target )
	{
		if ( Application.IsDedicatedServer || target == _loopTarget ) return;
		var local = Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy )?.GameObject;
		var who = local is not null && Owner?.GameObject == local ? "Healer" : local is not null && (target ?? _loopTarget) == local ? "Target" : "World";
		_loop?.Stop( 0.1f );
		_loop = default;
		if ( target is null && Sounds.Sound( $"WeaponMedigun.HealingDetach{who}", "tf2" ) is { } detach ) GameObject.PlaySound( detach );
		if ( target is not null && Sounds.Sound( $"WeaponMedigun.Healing{who}", "tf2" ) is { } hum ) _loop = GameObject.PlaySound( hum );
		_loopTarget = target;
	}

	protected override void OnDisabled()
	{
		_beam.Clear();
		_loop?.Stop( 0.1f );
		_loop = default;
		_loopTarget = null;
		base.OnDisabled();
	}

	/// <summary>The charge meter's text.</summary>
	protected virtual string MeterLabel => Releasing ? "ÜBER" : ChargeLevel >= 1 ? "READY" : $"{(int)(ChargeLevel * 100)}%";
	/// <summary>The charge meter's icon, if any.</summary>
	protected virtual string MeterIcon( bool blue ) => null;

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		base.DrawHud( painter, crosshair );
		if ( !HasOwner || Owner.IsProxy ) return;
		var blue = Tf2Teams.HasTeam( Owner ) && Tf2Teams.IsBlue( Owner );
		Tf2Hud.CounterPanel( painter, crosshair * 2, blue, MeterIcon( blue ), MeterLabel, fill: ChargeLevel );
		if ( HealTarget.IsValid() && Npcs.HealthOf( HealTarget ) is { } health )
		{
			var size = crosshair * 2;
			var scale = size.y / 1080;
			Tf2Hud.Label( painter, $"Healing: {(int)health.Health}", new Rect( size.x / 2 - 200 * scale, size.y / 2 + 60 * scale, 400 * scale, 40 * scale ),
				26 * scale, Color.White, TextFlag.Center );
		}
	}
}

/// <summary>The medicgun_beam_red/blue particle from the Medi Gun's muzzle to its patient, drawn on every client.</summary>
internal sealed class MedigunBeam
{
	GameObject _effect, _start, _end, _target;
	string _name;

	public void Update( BaseCombatWeapon weapon, GameObject target, string name )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( !target.IsValid() )
		{
			Clear();
			return;
		}
		if ( target != _target || name != _name || !_effect.IsValid() )
		{
			Clear();
			_target = target;
			_name = name;
			_start = new GameObject( true, "Medigun beam start" ) { NetworkMode = NetworkMode.Never };
			_end = new GameObject( true, "Medigun beam end" ) { NetworkMode = NetworkMode.Never };
			Place( weapon, target );
			_effect = MountedEffects.Attach( name, _start, "tf2" );
			if ( _effect.IsValid() ) MountedEffects.SetPathEnds( _effect, _start, _end );
		}
		Place( weapon, target );
	}

	void Place( BaseCombatWeapon weapon, GameObject target )
	{
		if ( _start.IsValid() ) _start.WorldPosition = Tf2CModel.MuzzleOf( weapon ) ?? Projectile.LaunchOrigin( weapon );
		if ( _end.IsValid() ) _end.WorldPosition = Tf2Medigun.CenterOf( target );
	}

	public void Clear()
	{
		_effect?.Destroy();
		_start?.Destroy();
		_end?.Destroy();
		_effect = _start = _end = _target = null;
	}
}

/// <summary>
/// Host-side effects the TF2 weapons leave on characters: ÜberCharge invulnerability, afterburn, overheal and when each one
/// was last hurt. Values are the TF2 wiki's.
/// </summary>
public sealed class Tf2Conditions : GameObjectSystem<Tf2Conditions>, Component.IDamageable.IEvents
{
	/// <summary>A medigun heals to 150% of maximum health; the extra drains away over 15 seconds once it stops.</summary>
	public const float MaxBoost = 1.5f, BoostDrainTime = 15;
	/// <summary>An ÜberCharge stays on for a second after the beam lets go.</summary>
	public const float InvulnLinger = 1;
	/// <summary>Afterburn deals 4 every half second for 3 to 10 seconds, depending how long the target was in the flames.</summary>
	public const float BurnDamage = 4, BurnInterval = 0.5f, MaxBurn = 10, MinBurn = 3;

	sealed class Fire
	{
		public float Left;
		public RealTimeUntil Tick;
		public GameObject Source;
		public BaseCombatWeapon Weapon;
	}

	readonly Dictionary<GameObject, RealTimeSince> _lastHurt = new();
	readonly Dictionary<GameObject, RealTimeSince> _lastHealed = new();
	readonly Dictionary<GameObject, RealTimeUntil> _uber = new();
	readonly Dictionary<GameObject, float> _overhealCarry = new();
	readonly Dictionary<GameObject, Fire> _fires = new();
	static readonly Dictionary<GameObject, GameObject> _flames = new();

	public Tf2Conditions( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishFixedUpdate, 0, Tick, "Tf2Conditions" );
	}

	// ---- Afterburn ----

	/// <summary>
	/// Sets <paramref name="target"/> alight, or keeps them burning longer, on the host. Each flame adds <paramref name="add"/>
	/// seconds. Pyros and Übered characters don't burn.
	/// </summary>
	public static void Ignite( GameObject target, GameObject attacker, BaseCombatWeapon weapon, float add )
	{
		if ( Current is not { } self || !target.IsValid() || !Networking.IsHost || IsInvulnerable( target ) ) return;
		var player = target.GetComponent<PlayerController>();
		if ( player.IsValid() && Tf2Teams.ClassOf( player ) == "pyro" ) return;
		if ( Tf2SniperWearable.WornBy<Tf2DangerShield>( target ) is not null ) return;
		if ( !self._fires.TryGetValue( target, out var fire ) )
		{
			self._fires[target] = fire = new Fire { Tick = BurnInterval };
			Tf2Status.Add( target, Tf2Cond.Burning, -1, attacker, weapon );
			BurnEffect( target, true, player.IsValid() && Tf2Teams.IsBlue( player ) );
		}
		fire.Left = Math.Clamp( fire.Left + add, MinBurn, MaxBurn );
		fire.Source = attacker;
		fire.Weapon = weapon;
	}

	public static bool IsBurning( GameObject target ) => Current is { } self && target.IsValid() && self._fires.ContainsKey( target );

	/// <summary>Puts the fire out, as airblast, a jar, an ÜberCharge or a resupply cabinet do.</summary>
	public static void Extinguish( GameObject target )
	{
		if ( Current is not { } self || !target.IsValid() || !self._fires.Remove( target ) ) return;
		Tf2Status.Remove( target, Tf2Cond.Burning );
		BurnEffect( target, false, false );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void BurnEffect( GameObject target, bool on, bool blue )
	{
		if ( !target.IsValid() || Application.IsDedicatedServer ) return;
		if ( _flames.Remove( target, out var old ) ) old?.Destroy();
		var sound = Sounds.Sound( on ? "Fire.Engulf" : "TFPlayer.FlameOut", "tf2" );
		if ( sound is not null ) Sound.Play( sound, target.WorldPosition );
		if ( !on ) return;
		var flames = MountedEffects.Attach( blue ? "burningplayer_blue" : "burningplayer_red", target, "tf2", new Transform( Vector3.Up * 40 ) );
		if ( flames.IsValid() ) _flames[target] = flames;
	}

	void Burn()
	{
		foreach ( var (target, fire) in _fires.ToList() )
		{
			if ( !target.IsValid() || Npcs.HealthOf( target ) is not { Health: > 0 } )
			{
				Extinguish( target );
				continue;
			}
			fire.Left -= Time.Delta;
			if ( fire.Tick <= 0 )
			{
				fire.Tick = BurnInterval;
				var hit = new DamageInfo
				{
					Damage = BurnDamage,
					Position = target.WorldPosition + Vector3.Up * 40,
					Attacker = fire.Source.IsValid() ? fire.Source : target,
					Weapon = fire.Weapon.IsValid() ? fire.Weapon.GameObject : null
				};
				hit.Tags.Add( "burn" );
				foreach ( var victim in target.GetComponents<Component.IDamageable>() ) victim.OnDamage( hit );
				Tf2Damage.RecordDamage( fire.Source, BurnDamage, Tf2Crit.None );
			}
			if ( fire.Left <= 0 ) Extinguish( target );
		}
	}

	// ---- Healing and ÜberCharge ----

	/// <summary>The most a medigun can heal this character to: 150% of their maximum, rounded down to a multiple of 5.</summary>
	public static float MaxBuffedHealth( Component.IDamageable health, float boost = MaxBoost ) =>
		health is Component part && Tf2SniperWearable.WornBy<Tf2Razorback>( part.GameObject ) is not null ? health.MaxHealth
		: MathF.Floor( health.MaxHealth * boost / 5 ) * 5;

	/// <summary>Seconds since <paramref name="target"/> last took damage, or a long time if never.</summary>
	public static float SinceDamaged( GameObject target ) =>
		Current is { } self && target.IsValid() && self._lastHurt.TryGetValue( target, out var since ) ? since : 999;

	/// <summary>Marks a medigun topping <paramref name="target"/> up, which holds off the overheal drain.</summary>
	internal static void Healed( GameObject target )
	{
		if ( Current is { } self && target.IsValid() ) self._lastHealed[target] = 0;
	}

	/// <summary>Keeps <paramref name="target"/> invulnerable for <see cref="InvulnLinger"/> more seconds.</summary>
	internal static void Invulnerable( GameObject target )
	{
		if ( Current is not { } self || !target.IsValid() ) return;
		self._uber[target] = InvulnLinger;
		Tf2Status.Add( target, Tf2Cond.Ubercharged, InvulnLinger );
		Extinguish( target );
	}

	/// <summary>Whether this character is under an ÜberCharge, on the host.</summary>
	public static bool IsInvulnerable( GameObject target ) =>
		Current is { } self && target.IsValid() && self._uber.TryGetValue( target, out var left ) && left > 0;

	void Component.IDamageable.IEvents.OnDamaging( Component.IDamageable.DamageEvent e )
	{
		if ( Networking.IsHost && e.Victim.IsValid() && IsInvulnerable( e.Victim ) ) e.Cancelled = true;
	}

	void Component.IDamageable.IEvents.OnDamaged( Component.IDamageable.DamageEvent e )
	{
		if ( e.Victim.IsValid() && e.AcceptedDamage > 0 ) _lastHurt[e.Victim] = 0;
	}

	/// <summary>Overheal above maximum drains at a steady rate, so a full overheal is gone in 15 seconds.</summary>
	void DrainOverheal()
	{
		foreach ( var (target, healed) in _lastHealed.ToList() )
		{
			if ( !target.IsValid() || Npcs.HealthOf( target ) is not { Health: > 0 } health )
			{
				_lastHealed.Remove( target );
				_overhealCarry.Remove( target );
				continue;
			}
			if ( healed < 0.2f || health.Health <= health.MaxHealth ) continue;
			var carry = _overhealCarry.GetValueOrDefault( target ) + (MaxBuffedHealth( health ) - health.MaxHealth) / BoostDrainTime * Time.Delta;
			var lose = MathF.Floor( carry );
			_overhealCarry[target] = carry - lose;
			if ( lose > 0 ) health.Health = MathF.Max( health.MaxHealth, health.Health - lose );
		}
	}

	void Tick()
	{
		if ( !Networking.IsHost || Scene.IsEditor ) return;
		Burn();
		DrainOverheal();
		foreach ( var gone in _lastHurt.Keys.Where( x => !x.IsValid() ).ToList() ) _lastHurt.Remove( gone );
		foreach ( var gone in _uber.Keys.Where( x => !x.IsValid() ).ToList() ) _uber.Remove( gone );
		foreach ( var gone in _flames.Keys.Where( x => !x.IsValid() ).ToList() ) _flames.Remove( gone );
	}
}
