using System;
using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class BrushVehicle : MapEntity, Component.IPressable
{
	[Property] public float MaxSpeed { get; set; }
	[Property] public float StartSpeed { get; set; }
	[Property] public float Height { get; set; }
	[Property] public float Length { get; set; }
	[Property] public float Width { get; set; }
	[Property] public bool NoPitch { get; set; }
	[Property] public bool NoControl { get; set; }
	[Property] public Vector3 PlacedOrigin { get; set; }
	[Property] public BBox Controls { get; set; }
	[Property] public string EngineSample { get; set; }
	[Property] public string BrakeSample { get; set; }
	[Property] public float Volume { get; set; }
	[Sync( SyncFlags.FromHost )] public float Speed { get; private set; }
	[Sync( SyncFlags.FromHost )] bool MotorRunning { get; set; }
	SoundHandle _motor;

	VehicleDriver _driver;
	int _throttle, _steer, _wheel;
	TimeUntil _coast, _center, _inputTick, _turnTick;
	float _fallSpeed;

	internal static BrushVehicle Create( HalfLifeMount mount, GameObject brush, Entity entity )
	{
		brush.NetworkMode = NetworkMode.Object;
		var v = brush.AddComponent<BrushVehicle>();
		v.PlacedOrigin = brush.WorldPosition;
		var bounds = brush.GetBounds();
		v.Controls = new BBox( bounds.Mins - v.PlacedOrigin, bounds.Maxs - v.PlacedOrigin + Vector3.Up * 72 );
		v.MaxSpeed = entity.GetFloat( "speed" );
		if ( v.MaxSpeed == 0 ) v.MaxSpeed = 165;
		v.StartSpeed = entity.GetFloat( "startspeed" );
		v.Height = entity.GetFloat( "height" );
		v.Length = entity.GetFloat( "length" );
		v.Width = entity.GetFloat( "width" );
		v.NoPitch = (entity.SpawnFlags & 1) != 0;
		v.NoControl = (entity.SpawnFlags & 2) != 0;
		var sound = entity.GetInt( "sounds" );
		if ( sound == 0 ) sound = 3;
		int sample = sound switch { >= 1 and <= 4 => sound, 5 => 6, _ => 7 };
		v.EngineSample = mount.NpcAudio.Find( $"plats/vehicle{sample}.wav" );
		if ( sound < 5 ) v.BrakeSample = mount.NpcAudio.Find( "plats/vehicle_brake1.wav" );
		v.Volume = entity.GetInt( "volume" ) * 0.1f;
		if ( v.Volume == 0 ) v.Volume = 1;
		return v;
	}

	protected override void OnStart()
	{
		if ( !Networking.IsHost || !Map.IsValid() || Map.Find( Target ) is not PathNode { IsTrack: true } path ) return;
		var ahead = path.WorldPosition;
		path.LookAhead( ref ahead, Length, false );
		var direction = path.WorldPosition - ahead;
		if ( NoPitch ) direction = direction.WithZ( 0 );
		WorldRotation = direction.IsNearlyZero() ? Rotation.FromYaw( 180 ) : Rotation.LookAt( direction, Vector3.Up );
		WorldPosition = path.WorldPosition + Vector3.Up * Height;
		Transform.ClearInterpolation();
		Speed = StartSpeed;
		MotorRunning = true;
	}

	public override void Trigger( GameObject activator = null )
	{
		if ( Speed == 0 ) TurnOn(); else TurnOff();
	}

	public override void TurnOn( GameObject activator = null )
	{
		if ( !Networking.IsHost || Speed != 0 ) return;
		Speed = MaxSpeed;
		MotorRunning = true;
	}

	public override void TurnOff( GameObject activator = null )
	{
		if ( !Networking.IsHost ) return;
		Speed = 0;
		MotorRunning = false;
	}

	public override void SetValue( float value, GameObject activator = null )
	{
		if ( !Networking.IsHost ) return;
		if ( value is 20 or 30 )
		{
			if ( _turnTick > 0 ) return;
			_wheel = (_wheel + (value == 20 ? 1 : -1)).Clamp( -8, 8 );
			_turnTick = 0.05f;
			_center = 0.075f;
			return;
		}
		if ( value == 0 || value >= 10 || MaxSpeed <= 0 ) return;
		var ratio = Speed / MaxSpeed;
		var delta = value > 0 ? Acceleration( Speed ) : ratio switch
		{
			> 0 => -0.0125f, > -0.05f => -0.0075f, > -0.1f => -0.01f, > -0.15f => -0.0125f,
			> -0.22f => -0.01375f, > -0.3f => -0.0175f, _ => -0.0125f
		};
		Speed = MaxSpeed * (ratio + delta).Clamp( -0.35f, 1 );
		_coast = 0.25f;
		MotorRunning = true;
	}

	// The retail vehicle uses a fixed acceleration of five and changes gear by world speed.
	static float Acceleration( float speed ) => speed switch
	{
		< 0 => 0.0075f, < 10 => 0.015f / 7 + 0.003f, < 20 => 0.02f / 6 + 0.0035f,
		< 30 => 0.025f / 6 + 0.0035f, < 45 => 0.0075f, < 60 => 0.0078f, < 80 => 0.0085f,
		< 100 => 0.00875f, < 150 => 0.016f / 6 + 0.004f, < 225 => 0.016f / 7 + 0.0035f,
		< 300 => 0.004875f, < 400 => 0.013f / 9 + 0.0025f, < 550 => 0.0037f, _ => 0.011f / 12 + 0.0025f
	};

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( _driver is not null && (!_driver.IsValid() || !CanDrive( _driver.GetComponent<PlayerController>() )) ) Release();
		if ( _throttle != 0 ) SetValue( _throttle );
		if ( _steer != 0 ) SetValue( _steer > 0 ? 20 : 30 );
		if ( _inputTick <= 0 )
		{
			_inputTick = 0.1f;
			if ( _throttle != 0 ) SetValue( _throttle );
			if ( _steer != 0 ) SetValue( _steer > 0 ? 20 : 30 );
			if ( _center <= 0 ) _wheel -= Math.Sign( _wheel );
			if ( _coast <= 0 ) Speed -= Math.Sign( Speed ) * MathF.Min( MathF.Abs( Speed ), 20 );
		}
		if ( Speed == 0 ) return;
		var ground = Scene.Trace.Ray( WorldPosition + Vector3.Up, WorldPosition + Vector3.Down * (Height + 48) )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "npc", "trigger" ).Run();
		var forward = -WorldRotation.Forward;
		Vector3 velocity;
		if ( ground.Hit && ground.Normal.z > 0.1f )
		{
			var along = (forward - ground.Normal * Vector3.Dot( forward, ground.Normal )).Normal;
			if ( along.IsNearlyZero() ) return;
			WorldRotation = Rotation.FromYaw( _wheel * 10 * Time.Delta ) * Rotation.LookAt( NoPitch ? -along.WithZ( 0 ) : -along, Vector3.Up );
			velocity = along * Speed;
			_fallSpeed = 0;
		}
		else
		{
			_fallSpeed = MathF.Max( -400, _fallSpeed + Scene.PhysicsWorld.Gravity.z * Time.Delta );
			velocity = forward * Speed + Vector3.Up * _fallSpeed;
		}
		var delta = velocity * Time.Delta;
		var lead = WorldPosition + forward * (Math.Sign( Speed ) * Length * 0.5f) + Vector3.Up * 16;
		var side = WorldRotation.Right * Width * 0.5f;
		var hit = Obstacle( lead );
		if ( !hit.Hit && Width > 0 ) hit = Obstacle( lead + side );
		if ( !hit.Hit && Width > 0 ) hit = Obstacle( lead - side );
		if ( hit.Hit && (hit.StartedSolid || hit.Normal.z < 0.65f) ) Speed = -Speed;
		else WorldPosition += delta;

		SceneTraceResult Obstacle( Vector3 point ) => Scene.Trace.Ray( point, point + forward * Math.Sign( Speed ) * MathF.Max( 16, delta.Length ) )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc" ).Run();
	}

	bool CanDrive( PlayerController player ) => !NoControl && player.IsValid() &&
		Controls.Contains( WorldTransform.PointToLocal( player.WorldPosition ) ) && MapState.PlayerVitals( player ) is { Health: > 0 };

	bool IPressable.Press( IPressable.Event e )
	{
		if ( !e.Source.IsValid() ) return false;
		Drive( e.Source.GetComponentInParent<PlayerController>() );
		return true;
	}

	[Rpc.Host]
	void Drive( PlayerController player )
	{
		if ( !CanDrive( player ) || _driver.IsValid() || (Rpc.Caller is {} caller && caller != (player.Network.Owner ?? Connection.Local)) ||
			player.GetComponent<VehicleDriver>().IsValid() ) return;
		_driver = player.GameObject.AddComponent<VehicleDriver>();
		_driver.Vehicle = this;
		player.Network.Refresh( _driver );
	}

	internal void InputFrom( VehicleDriver driver, int throttle, int steer, bool release )
	{
		if ( driver != _driver || !Networking.IsHost ) return;
		if ( release ) { Release(); return; }
		_throttle = Math.Sign( throttle );
		_steer = Math.Sign( steer );
	}

	void Release()
	{
		if ( _driver.IsValid() ) _driver.Destroy();
		_driver = null;
		_throttle = _steer = 0;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || EngineSample is null ) return;
		if ( !MotorRunning )
		{
			StopMotor();
			return;
		}
		var pitch = MathF.Min( 2, 0.6f + MathF.Abs( Speed ) * (1.4f / 1500) );
		if ( !_motor.IsValid() )
		{
			NpcAudio.Play( BrakeSample, WorldPosition, Volume );
			_motor = NpcAudio.Play( EngineSample, WorldPosition, Volume, pitch );
		}
		if ( !_motor.IsValid() ) return;
		_motor.Position = WorldPosition;
		_motor.Pitch = pitch;
	}

	void StopMotor()
	{
		_motor?.Stop();
		_motor = null;
	}

	protected override void OnDisabled()
	{
		if ( Networking.IsHost ) Release();
		StopMotor();
	}
}
