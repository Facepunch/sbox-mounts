namespace Source1.Tf2;

[Title( "Minigun" )]
[Category( "Team Fortress 2" )]
public sealed class Minigun : Weapon
{
	public override void DrawCrosshair( Painter painter, Vector2 center ) => Tf2Hud.Crosshair( this, painter, center, Scene.Camera.ScreenRect.Height );

	public enum SpinState { Idle, WindUp, Spinning, Firing, Empty }

	[Sync] SpinState State { get; set; }
	SpinState _presented;
	BaseWeaponModel _model;
	SoundHandle _sound;
	GameObject _flash, _brass, _barrel;
	Angles _barrelRest;
	readonly AnimationPlayer _worldAnimation = new();
	static readonly (string, bool)[] WorldSequences = [("idle", true), ("spool_up", false), ("fire_loop", true), ("spool_down", false)];
	float _barrelSpeed, _barrelAngle;
	int _tracerCount;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		EntityPrefab.WeaponSet<Minigun>( "tf2", WeaponBucket.Primary, "minigun", "Minigun", "models/weapons/w_models/w_minigun.mdl",
			"models/weapons/v_models/v_minigun_heavy.mdl", w =>
			{
				w.DisplayName = "Minigun";
				w.PreferredSlot = 0;
				w.HoldType = "rifle";
				w.UsesClips = false;
				w.StartingAmmo = 200;
				w.PrimaryAmmoType = Tf2Gun.Ammo( "tf_weapon_minigun" );
				w.PrimaryAutomatic = w.SecondaryAutomatic = true;
				w.PrimaryDelay = w.SecondaryDelay = 0.1f;
				w.UsableByNpcs = false;
				w.Ballistics = w.Ballistics with { Damage = 9, Pellets = 4, Range = 8192, Radius = 0, SpreadBase = 4.574f, SpreadGrowth = 0 };
			}, v => { v.ReplaceHands = false; v.FieldOfView = 54; } );

	internal override bool ShouldPlayIdle => State == SpinState.Idle;
	internal override IEnumerable<(string Name, bool Loop)> AdditionalViewSequences => [("fire", true), ("spool_up", false), ("spool_idle", true), ("spool_down", false)];
	static readonly Tf2WeaponProfile Profile = Tf2WeaponProfile.For( "tf_weapon_minigun" );

	public override void PrimaryAttack() => Spin( true );

	/// <summary>
	/// The engine's volley, but each bullet takes TF2's distance ramp-up and falloff, and the volley can be a random crit
	/// (rolled once a second, then 2 seconds of crits, as TF2 does for rapid-fire weapons).
	/// </summary>
	void FireVolley()
	{
		if ( IsHeld && !TakePrimaryAmmo( 1 ) ) return;
		var attacker = AimIgnoreRoot;
		var crit = Tf2Damage.RollCrit( attacker, Profile );
		var aim = AimRay;
		var spread = CurrentSpread;
		var effects = new ShotEffect[Ballistics.Pellets];
		Vector3? critAt = null;
		for ( var i = 0; i < effects.Length; i++ )
		{
			var ray = aim with { Forward = aim.Forward.WithAimCone( spread.x, spread.y ) };
			var hit = BulletTrace( ray, Ballistics.Range, Ballistics.Radius ).Run();
			effects[i] = new ShotEffect( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, ImpactSurface( hit ), hit.StartPosition, NoEvents: i > 0 );
			if ( !hit.Hit ) continue;
			var damage = Tf2Damage.Scale( Ballistics.Damage, hit.Distance, Profile, crit );
			ShootBullet( hit, damage, Ballistics.Force, Tf2Damage.Tags( crit, DamageTags.Bullet ) );
			if ( hit.GameObject?.GetComponentInParent<Component.IDamageable>() is null ) continue;
			Tf2Damage.RecordDamage( attacker, damage, crit );
			critAt ??= hit.HitPosition;
		}
		TimeSinceShoot = 0;
		ShootEffects( effects );
		if ( crit != Tf2Crit.None && critAt is { } position ) Tf2Damage.CritEffect( position, crit == Tf2Crit.Mini );
	}
	public override void SecondaryAttack() => Spin( false );
	public override void DryFire() => Spin( true );

	protected override void Think()
	{
		base.Think();
		if ( State != SpinState.Idle && !Input.Down( "attack1" ) && !Input.Down( "attack2" ) && NextPrimaryFire <= 0 )
			State = SpinState.Idle;
	}

	void Spin( bool fire )
	{
		if ( IsDeploying ) return;
		if ( State == SpinState.Idle )
		{
			State = SpinState.WindUp;
			SetNextFire( 0.75f );
			return;
		}
		State = !fire ? SpinState.Spinning : !IsHeld || HasPrimaryAmmo() ? SpinState.Firing : SpinState.Empty;
		SetNextFire( PrimaryDelay );
		if ( State == SpinState.Firing ) FireVolley();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer ) return;
		var model = WeaponModel;
		if ( !model.IsValid() || !model.Renderer.IsValid() || !model.Renderer.Model.IsValid() ) return;
		var renderer = model.Renderer;
		var world = model is not Source1.SourceViewModel && _worldAnimation.Ensure( renderer, WorldSequences, "idle" );
		if ( world )
		{
			if ( State == SpinState.Idle && _worldAnimation.Current == "spool_down" && _worldAnimation.Finished )
				_worldAnimation.Play( "idle" );
			_worldAnimation.Tick();
		}
		var wasSpinning = _barrelSpeed > 0;
		_barrelSpeed = _barrelSpeed.Approach( State == SpinState.Idle ? 0 : 20, 6 * Time.Delta );
		if ( wasSpinning && _barrelSpeed == 0 ) _sound?.Stop();
		_barrelAngle = (_barrelAngle + _barrelSpeed.RadianToDegree() * Time.Delta) % 360;
		if ( _model != model || !_barrel.IsValid() )
		{
			ReleaseBarrel();
			_barrel = renderer.GetBoneObject( model is Source1.SourceViewModel ? "v_minigun_barrel" : "barrel" );
			if ( _barrel.IsValid() )
			{
				_barrelRest = _barrel.LocalRotation.Angles();
				_barrel.Flags |= GameObjectFlags.ProceduralBone;
			}
		}
		if ( _barrel.IsValid() )
		{
			// The viewmodel rolls the barrel. The world model's axle is its local Z axis.
			var angles = _barrelRest;
			angles.roll = _barrelAngle;
			_barrel.LocalRotation = model is Source1.SourceViewModel ? angles.ToRotation() : Rotation.FromYaw( _barrelAngle );
		}
		if ( _presented == State && _model == model ) return;
		var changed = _presented != State;
		_presented = State;
		_model = model;
		if ( changed )
		{
			_sound?.Stop();
			var role = State switch
			{
				SpinState.WindUp => "WindUp", SpinState.Spinning => "Spin", SpinState.Firing => "Fire",
				SpinState.Empty => "ClipEmpty", _ => "WindDown"
			};
			if ( Sounds.Sound( $"Weapon_Minigun.{role}", "tf2" ) is { } sound )
				_sound = Sounds.PlayWeaponSound( this, sound );
		}

		StopEmission();
		if ( State == SpinState.Firing )
		{
			_flash = Attach( "muzzle", "muzzle_minigun_constant" );
			_brass = Attach( "eject_brass", "eject_minigunbrass" );
		}
		if ( model is SourceViewModel view && (State != SpinState.Idle || changed) )
			view.PlaySequence( State switch { SpinState.Idle => "spool_down", SpinState.WindUp => "spool_up",
				SpinState.Firing => "fire", _ => "spool_idle" } );
		else if ( world ) _worldAnimation.Play( State switch { SpinState.Idle => changed ? "spool_down" : "idle",
			SpinState.WindUp => "spool_up", _ => "fire_loop" }, blend: true );
	}

	GameObject Attach( string attachment, string effect )
	{
		var anchor = _model.Renderer.GetAttachmentObject( attachment );
		if ( !anchor.IsValid() ) return null;
		if ( _model is SourceViewModel view ) anchor = view.EffectAnchor( anchor );
		return MountedEffects.Attach( effect, anchor, "tf2" );
	}

	void ReleaseBarrel()
	{
		if ( _barrel.IsValid() ) _barrel.Flags &= ~GameObjectFlags.ProceduralBone;
		_barrel = null;
	}

	void StopEmission()
	{
		if ( _flash.IsValid() ) ITemporaryEffect.DisableLoopingEffects( _flash );
		if ( _brass.IsValid() ) ITemporaryEffect.DisableLoopingEffects( _brass );
		_flash = _brass = null;
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		if ( !Application.IsDedicatedServer )
		{
			OnShootImpact( shot );
			if ( (_tracerCount++ & 1) == 0 && WeaponModel is { } model && model.Renderer?.GetAttachmentObject( "muzzle" ) is { } muzzle )
			{
				var start = model is SourceViewModel view ? view.DrawnPosition( muzzle ) : muzzle.WorldPosition;
				MountedEffects.Spawn( "bullet_tracer01_red", new Transform( start ), "tf2", shot.HitPosition );
			}
		}
		if ( !shot.NoEvents ) PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void OnDisabled()
	{
		if ( !IsProxy ) State = SpinState.Idle;
		_presented = SpinState.Idle;
		ReleaseBarrel();
		_model = null;
		_worldAnimation.Dispose();
		_sound?.Stop();
		StopEmission();
		base.OnDisabled();
	}
}
