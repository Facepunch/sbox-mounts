namespace Source1.Bgt;

public sealed class RoboRatWeapon : Weapon
{
	[Sync( SyncFlags.FromHost )] internal RoboRat Rat { get; private set; }
	[Sync] internal Vector3 Drive { get; private set; }
	System.IDisposable _input;
	Texture _vision, _battery, _charge;

	public override void PrimaryAttack()
	{
		SetNextFire( PrimaryDelay );
		UseRat();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void UseRat()
	{
		if ( !Active || !HasOwner ) return;
		if ( Rat.IsValid() ) { Rat.Detonate(); return; }

		var yaw = Rotation.FromYaw( Owner.EyeAngles.yaw );
		var position = Owner.WorldPosition + yaw.Forward * 15 + Vector3.Up * 40;
		var trace = Scene.Trace.Ray( Owner.WorldPosition + Vector3.Up * 40, position ).Size( RoboRat.Bounds )
			.IgnoreGameObjectHierarchy( Owner.GameObject ).WithoutTags( "trigger" ).Run();
		if ( trace.Hit || trace.StartedSolid ) { Feedback( false ); return; }
		Rat = Projectile.Launch( this, AttackInstigator, Projectile.Kinds.BgtRoboRat, position, Vector3.Zero, 300, 200, rotation: yaw ) as RoboRat;
		if ( Rat.IsValid() ) Feedback( true );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Feedback( bool deployed )
	{
		if ( deployed )
		{
			WeaponModel?.OnAttack();
			PostWeaponEvent( WeaponEvents.Attack );
		}
		Sounds.PlayWeaponSound( this, deployed ? "melee_hit" : "empty" );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( IsProxy ) return;
		bool driving = Active && HasOwner && Rat.IsValid();
		if ( driving && _input is null )
			_input = Scene.AddHook( GameObjectSystem.Stage.StartFixedUpdate, 0, ReadMovement, nameof( RoboRatWeapon ), "Steer Robo-Rat" );
		if ( !driving ) StopDriving();
	}

	void ReadMovement()
	{
		if ( !Active || !HasOwner || !Rat.IsValid() ) return;
		Drive = Rotation.FromYaw( Owner.EyeAngles.yaw ) * Input.AnalogMove.WithZ( 0 ).ClampLength( 1 );
		Input.AnalogMove = Vector3.Zero;
		Input.Clear( "jump" );
	}

	void StopDriving()
	{
		_input?.Dispose();
		_input = null;
		if ( !IsProxy ) Drive = Vector3.Zero;
	}

	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		base.ModifyCamera( camera, ref view );
		if ( !Rat.IsValid() ) return;
		view.Position = Rat.WorldPosition + Vector3.Up * RoboRat.Bounds.Maxs.z;
		view.Rotation = Owner.EyeAngles.ToRotation();
		// BGT authors its horizontal FOV at 4:3.
		float vertical = Screen.CreateVerticalFieldOfView( 120, 0.75f );
		view.FieldOfView = camera.FovAxis == CameraComponent.Axis.Vertical ? vertical
			: Screen.CreateVerticalFieldOfView( vertical, camera.ScreenRect.Width / camera.ScreenRect.Height );
	}

	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		if ( ViewModel.IsValid() ) ViewModel.Enabled = !Rat.IsValid();
		base.PlaceViewModel( camera, view );
	}

	protected override void OnDisabled()
	{
		StopDriving();
		base.OnDisabled();
	}

	protected override void OnHolstered()
	{
		StopDriving();
		base.OnHolstered();
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		if ( !Rat.IsValid() ) { base.DrawHud( painter, crosshair ); return; }
		var screen = Scene.Camera.ScreenRect.Size;
		var scale = screen.y / 480;
		var center = screen * 0.5f;
		_vision ??= MountedEffects.SpriteTexture( "hud/rat_o_vision", "bgt" );
		_battery ??= MountedEffects.SpriteTexture( "hud/roborat_battery", "bgt" );
		_charge ??= MountedEffects.SpriteTexture( "hud/roborat_battery_full", "bgt" );
		using var scope = painter.Scope();
		if ( _vision.IsValid() ) painter.Texture( _vision, new Rect( Vector2.Zero, screen ) );
		var bar = new Rect( center + new Vector2( -27, 114 ) * scale, new Vector2( 54, 34 ) * scale );
		painter.TextStyle = new TextStyle( "Tahoma", 10 * scale, Color.White ) { Alignment = TextFlag.Center };
		painter.Text( "BATTERY", new Rect( center + new Vector2( -33, 98 ) * scale, new Vector2( 60, 12 ) * scale ) );
		if ( _battery.IsValid() ) painter.Texture( _battery, bar );
		painter.Clip( new Rect( bar.Position, bar.Size.WithX( bar.Width * Rat.Charge ) ) );
		if ( _charge.IsValid() ) painter.Texture( _charge, bar );
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		if ( !Rat.IsValid() ) Mount.DrawCrosshair( this, painter, center );
	}
}

[WeaponProjectile( Projectile.Kinds.BgtRoboRat, Model = "models/weapons/w_models/w_roborat.mdl" )]
public sealed class RoboRat : Projectile, Component.IDamageable
{
	internal static readonly BBox Bounds = new( new Vector3( -15, -10, 0 ), new Vector3( 19, 10, 18 ) );
	protected override float? Physical => 10;
	protected internal override BlastMode Blast => BlastMode.Traced;
	[Sync( SyncFlags.FromHost )] TimeUntil BatteryExpires { get; set; }
	internal float Charge => ((float)BatteryExpires / 30).Clamp( 0, 1 );
	[Sync( SyncFlags.FromHost )] bool Running { get; set; }
	float _health = 50;
	bool _exploded;
	bool? _running;
	SoundHandle _motor, _alarm;
	bool? _lowBattery;
	RoboRatWeapon Remote => Weapon as RoboRatWeapon;

	protected override Collider CreateCollider( float halfSize )
	{
		var box = GameObject.AddComponent<BoxCollider>();
		box.Center = Bounds.Center;
		box.Scale = Bounds.Size;
		return box;
	}

	protected override void OnStart()
	{
		base.OnStart();
		if ( !Networking.IsHost ) return;
		BatteryExpires = 30;
		GetComponent<Rigidbody>().Locking = new PhysicsLock { Pitch = true, Roll = true };
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || _exploded ) return;
		if ( !Remote.IsValid() || !Remote.IsActive || !Attacker.IsValid() ) { GameObject.Destroy(); return; }
		if ( BatteryExpires <= 0 ) { Detonate(); return; }
		var body = GetComponent<Rigidbody>();
		var direction = Remote.Drive.WithZ( 0 ).ClampLength( 1 );
		body.Velocity = (direction * 220).WithZ( body.Velocity.z );
		if ( Remote.Holder is PlayerController driver ) WorldRotation = Rotation.FromYaw( driver.EyeAngles.yaw );
		Running = direction.LengthSquared > 0.01f;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer || !Renderer.IsValid() || !Renderer.Model.IsValid() || !Remote.IsValid() ) return;
		bool inside = !Remote.IsProxy;
		Renderer.Enabled = !inside;
		if ( inside && BatteryExpires > 0 )
		{
			bool low = BatteryExpires <= 10;
			if ( low != _lowBattery )
			{
				_lowBattery = low;
				_alarm?.Stop();
				if ( Sounds.Sound( low ? "Weapon_RoboRat.Warning_Loop" : "Weapon_RoboRat.Warning", "bgt" ) is { } alarm )
					_alarm = GameObject.PlaySound( alarm );
			}
		}
		if ( _running == Running ) return;
		_running = Running;
		var sequence = ModelSequences.Of( Renderer.Model ).Get( Running ? "run" : "idle" );
		Renderer.Animation.Graph = Renderer.Model.AnimationClips().SequenceGraph( sequence );
		Renderer.UseAnimGraph = true;
		_motor?.Stop();
		var name = $"Weapon_RoboRat.{(Running ? "Walk" : "Stand")}Loop_{(inside ? "In" : "Out")}";
		if ( Sounds.Sound( name, "bgt" ) is { } sound ) _motor = GameObject.PlaySound( sound );
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || damage.Damage <= 0 ) return;
		_health -= damage.Damage;
		if ( _health <= 0 ) Detonate();
	}

	internal void Detonate()
	{
		if ( _exploded ) return;
		_exploded = true;
		var weapon = Remote;
		Explode( particle: "standard_explosion", sound: "Weapon_RoboRat.Explode" );
		if ( weapon.IsValid() && weapon.Inventory.IsValid() ) weapon.Inventory.Remove( weapon );
	}

	protected override void OnDestroy()
	{
		_motor?.Stop();
		_alarm?.Stop();
		base.OnDestroy();
	}
}
