using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed partial class BrushTurret : MapEntity
{
	public enum Payload { Bullets, Rocket, Mortar, Laser }
	[Property] public Payload Weapon { get; set; }
	[Property] public string LaserName { get; set; }
	Maps.BeamEffect _laser;
	[Property] public int Magnitude { get; set; }
	[Property] public Angles Center { get; set; }
	[Property] public Angles Range { get; set; }
	[Property] public Angles Rate { get; set; }
	[Property] public Angles Tolerance { get; set; }
	[Property] public Vector3 Barrel { get; set; }
	[Property] public Vector2 SightRange { get; set; }
	[Property] public float Persistence { get; set; }
	[Property] public bool RequireSight { get; set; }
	[Property] public bool Active { get; set; }
	[Property] public float FireRate { get; set; }
	[Property] public float Spread { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public string Flash { get; set; }
	[Property] public string Smoke { get; set; }
	[Property] public float SpriteScale { get; set; }
	[Property] public SoundEvent RotateSound { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( UpdateRotateSound ) )] bool Turning { get; set; }
	SoundHandle _rotateSound;

	Vector3? _lastTarget;
	TimeUntil _think, _forget;
	float? _nextShot;

	internal static BrushTurret Create( MapBuilder map, GameObject brush, Entity entity )
	{
		brush.NetworkMode = NetworkMode.Object;
		var gun = brush.AddComponent<BrushTurret>();
		gun.Weapon = entity.ClassName switch { "func_tankrocket" => Payload.Rocket, "func_tankmortar" => Payload.Mortar, "func_tanklaser" => Payload.Laser, _ => Payload.Bullets };
		gun.RotateSound = map.BuildSoundEvent( entity.GetString( "rotatesound" ), 0.85f );
		gun.LaserName = entity.GetString( "laserentity" );
		gun.Magnitude = entity.GetInt( "iMagnitude" );
		gun.Center = entity.Angles;
		gun.Range = Limits( "range" );
		gun.Rate = Limits( "rate" );
		gun.Tolerance = Limits( "tolerance" );
		gun.Barrel = new( entity.GetFloat( "barrel" ), -entity.GetFloat( "barrely" ), entity.GetFloat( "barrelz" ) );
		gun.SightRange = new( entity.GetFloat( "minRange" ), entity.GetFloat( "maxRange" ) );
		gun.Persistence = entity.GetFloat( "persistence" );
		gun.RequireSight = (entity.SpawnFlags & 16) != 0;
		gun.Controllable = (entity.SpawnFlags & 32) != 0;
		gun.Active = (entity.SpawnFlags & 1) != 0;
		var rate = entity.GetFloat( "firerate" );
		gun.FireRate = rate > 0 ? rate : 1;
		gun.Spread = entity.GetInt( "firespread" ) switch { 1 => 0.025f, 2 => 0.05f, 3 => 0.1f, 4 => 0.25f, _ => 0 };
		var bullet = entity.GetInt( "bullet" );
		gun.Damage = bullet == 0 ? 0 : entity.GetFloat( "bullet_damage" );
		if ( gun.Damage == 0 )
			gun.Damage = bullet switch
			{
				1 => SuitItem.Skill >= 3 ? 8 : 5,
				2 => 2 + SuitItem.Skill.Clamp( 1, 3 ),
				3 => SuitItem.Skill <= 1 ? 8 : 10,
				_ => 0
			};
		gun.Flash = SpriteName( entity.GetString( "spriteflash" ) );
		gun.Smoke = SpriteName( entity.GetString( "spritesmoke" ) );
		gun.SpriteScale = entity.GetFloat( "spritescale", 1 );
		return gun;

		Angles Limits( string suffix ) => new( System.MathF.Abs( entity.GetFloat( "pitch" + suffix ) ), System.MathF.Abs( entity.GetFloat( "yaw" + suffix ) ), 0 );
		static string SpriteName( string path ) => path?.StartsWith( "sprites/", System.StringComparison.OrdinalIgnoreCase ) == true && path.Length > 12 ? path[8..^4] : null;
	}

	protected override void OnStart()
	{
		_think = 1;
		if ( !Networking.IsHost || !Map.IsValid() ) return;
		UsesTargetOutput = true;
		OnTrigger = Map.BuildOutput( Target );
	}

	public override void Trigger( GameObject activator = null )
	{
		if ( Controllable ) { ToggleOperator( activator ); return; }
		if ( Active ) TurnOff(); else TurnOn();
	}
	public override void TurnOn( GameObject activator = null )
	{
		if ( Controllable ) ToggleOperator( activator );
		else Active = true;
	}
	public override void TurnOff( GameObject activator = null )
	{
		if ( Controllable )
		{
			if ( Operator.IsValid() && Operator.GameObject == activator ) ReleaseOperator();
			return;
		}
		Active = false;
		Turning = false;
		_lastTarget = null;
		_nextShot = null;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( Operator is not null )
		{
			UpdateOperator();
			return;
		}
		if ( !Active || _think > 0 ) return;
		_think = 0.1f;
		var muzzle = WorldPosition + WorldRotation * Barrel;
		var player = Scene.GetAllComponents<PlayerController>().Where( p => MapState.PlayerVitals( p ) is { Health: > 0 } )
			.MinBy( p => p.WorldPosition.DistanceSquared( muzzle ) );
		bool visible = false;
		if ( player.IsValid() )
		{
			var eye = player.EyeTransform.Position;
			var distance = muzzle.Distance( eye );
			if ( distance >= SightRange.x && (SightRange.y <= 0 || distance <= SightRange.y) )
			{
				var sight = Scene.Trace.Ray( muzzle, eye ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( player.GameObject ).Run();
				visible = !sight.Hit;
				if ( visible ) _lastTarget = eye;
			}
		}
		if ( _lastTarget is not { } point ) return;
		var desired = ((point - WorldPosition).EulerAngles - Center).Normal;
		var error = Aim( desired, 0.1f );
		visible &= System.MathF.Abs( desired.yaw ) <= Range.yaw;
		if ( visible ) _forget = Persistence;
		bool aligned = System.MathF.Abs( error.pitch ) < Tolerance.pitch && System.MathF.Abs( error.yaw ) < Tolerance.yaw;
		muzzle = WorldPosition + WorldRotation * Barrel;
		if ( RequireSight )
		{
			var hit = Scene.Trace.Ray( muzzle, muzzle + WorldRotation.Forward * muzzle.Distance( point ) ).IgnoreGameObjectHierarchy( GameObject ).Run();
			aligned = player.IsValid() && hit.GameObject?.GetComponentInParent<PlayerController>() == player;
		}
		if ( (!visible && _forget <= 0) || !aligned ) { _nextShot = null; return; }
		_nextShot ??= Time.Now + 1 / FireRate;
		if ( _nextShot > Time.Now ) return;
		var shots = 1 + (int)((Time.Now - _nextShot.Value) * FireRate);
		_nextShot += shots / FireRate;
		Discharge( muzzle, shots );
	}

	Angles Aim( Angles desired, float step )
	{
		var clipped = new Angles( desired.pitch.Clamp( -Range.pitch, Range.pitch ), desired.yaw.Clamp( -Range.yaw, Range.yaw ), 0 );
		var angles = WorldRotation.Angles();
		var error = (Center + clipped - angles).Normal;
		var turn = new Angles( error.pitch.Clamp( -step * Rate.pitch, step * Rate.pitch ), error.yaw.Clamp( -step * Rate.yaw, step * Rate.yaw ), 0 );
		WorldRotation = Rotation.From( angles + turn );
		Turning = RotateSound is not null && (System.MathF.Abs( turn.pitch ) > step || System.MathF.Abs( turn.yaw ) > step);
		return error;
	}

	void UpdateRotateSound( bool before, bool turning )
	{
		if ( !turning ) _rotateSound?.Stop();
		else if ( GameObject.Active && !Application.IsDedicatedServer && RotateSound is not null && !_rotateSound.IsValid() )
			_rotateSound = GameObject.PlaySound( RotateSound );
	}

	void Discharge( Vector3 muzzle, int shots )
	{
		switch ( Weapon )
		{
			case Payload.Bullets when Damage > 0:
				Npc.TraceBullets( GameObject, muzzle, muzzle + WorldRotation.Forward, shots, Damage, Spread, 4096, 1, Operator?.GameObject );
				break;
			case Payload.Rocket:
				for ( int i = 0; i < shots; i++ ) PlayerRocket.Launch( GameObject, muzzle, WorldRotation.Forward, 100 );
				break;
			case Payload.Laser:
				if ( !Laser.IsValid() ) return;
				for ( int i = 0; i < shots; i++ )
				{
					var hit = TraceShot( muzzle );
					Laser.HitWithLaser( muzzle, hit );
					ShowLaser( muzzle, hit.EndPosition );
				}
				break;
			case Payload.Mortar:
				var impact = TraceShot( muzzle ).EndPosition;
				var floor = Scene.Trace.Ray( impact + Vector3.Up * 8, impact + Vector3.Down * 32 ).WithoutTags( "player", "npc", "trigger" ).Run();
				Blast.Detonate( GameObject, GameObject, floor.Hit ? floor.EndPosition : impact, floor.Normal, Magnitude, floor.Hit );
				break;
		}
		ShowMuzzle( muzzle );
		Fire( OnTrigger, GameObject );
	}

	Maps.BeamEffect Laser => _laser.IsValid() ? _laser : _laser = Map?.FindAll( LaserName ).OfType<Maps.BeamEffect>().FirstOrDefault( beam => beam.Laser );

	SceneTraceResult TraceShot( Vector3 muzzle ) =>
		Scene.Trace.Ray( muzzle, muzzle + Npc.SpreadDirection( WorldRotation, Spread ) * 4096 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).UseHitboxes().Run();

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowLaser( Vector3 muzzle, Vector3 end ) => Laser?.Pulse( muzzle, end );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowMuzzle( Vector3 muzzle )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( Flash is not null ) Blast.SpriteEffect( "Turret flash", Flash, muzzle, SpriteScale, 60 );
		if ( Smoke is not null ) Blast.SpriteEffect( "Turret smoke", Smoke, muzzle, SpriteScale, Game.Random.Float( 15, 20 ), additive: false );
	}
}
