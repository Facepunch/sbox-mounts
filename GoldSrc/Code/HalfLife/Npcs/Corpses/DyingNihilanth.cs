namespace GoldSrc.HalfLife;

[Hide]
public sealed class DyingNihilanth : NpcCorpse
{
	[Property] public NihilanthEnding Ending { get; set; }
	float _rise, _turn;
	bool _arrived;
	TimeUntil _nextDischarge;
	ParticleEffect _balls;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( !_arrived )
		{
			_rise = System.MathF.Min( _rise + Time.Delta * 100, 300 );
			var altitude = Ending.IsValid() ? Ending.Altitude : 4096;
			var distance = altitude - WorldPosition.z;
			WorldPosition += Vector3.Up * distance.Clamp( -_rise * Time.Delta, _rise * Time.Delta );
			if ( System.MathF.Abs( altitude - WorldPosition.z ) < 16 )
			{
				_arrived = true;
				if ( Ending.IsValid() ) Ending.FireDeathTargets( GameObject );
			}
		}
		WorldRotation *= Rotation.FromYaw( _turn * Time.Delta );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Renderer.IsValid() || !Renderer.Animation.IsValid || _nextDischarge > 0 ) return;
		_nextDischarge = 0.1f;
		if ( Networking.IsHost ) _turn = (_turn + Game.Random.Float( -12, 12 )).Clamp( -100, 100 );
		int index = Game.Random.Int( 1, 4 );
		var origin = Renderer.GetAttachment( $"attachment{index}" )?.Position ?? WorldPosition;
		var axis = index switch { 1 => WorldRotation.Up, 2 => WorldRotation.Forward, 3 => WorldRotation.Left, _ => WorldRotation.Right };
		var trace = Scene.Trace.Ray( origin, origin + (axis * 2 + Vector3.Random) * 4096 ).IgnoreGameObjectHierarchy( GameObject ).Run();
		EnergyBeam.Show( origin, trace.EndPosition, new Color32( 64, 128, 255 ), "laserbeam", "Nihilanth death beam", 10, 0.5f );

		if ( !_balls.IsValid() )
		{
			if ( Sandbox.Mounting.Directory.Get( "hl1" ) is not HalfLifeMount mount || mount.GetIndexedSprite( "exit1" ) is not { } sprite ) return;
			var go = new GameObject( GameObject, false, "Nihilanth death spheres" );
			go.NetworkMode = NetworkMode.Never;
			go.LocalPosition = Vector3.Zero;
			_balls = go.AddComponent<ParticleEffect>();
			_balls.Lifetime = 5;
			_balls.InitialScale = 32;
			_balls.Collision = true;
			_balls.DieOnCollisionChance = 1;
			go.AddComponent<ParticleSpriteRenderer>().Sprite = sprite;
			go.Enabled = true;
		}
		var head = Renderer.GetAttachment( "attachment1" )?.Position ?? WorldPosition;
		var ball = _balls.Emit( head, 0 );
		if ( ball is not null ) ball.Velocity = new Vector3( Game.Random.Float( -0.7f, 0.7f ), Game.Random.Float( -0.7f, 0.7f ), 1 ) * 600;
	}
}

[Hide]
public sealed class NihilanthEnding : Maps.MapEntity
{
	[Property] public GameObject Enemy { get; set; }
	[Property] public float Altitude { get; set; } = 4096;

	protected override void OnStart()
	{
		if ( Map.IsValid() && Map.Find( "n_max" ) is { } marker ) Altitude = marker.WorldPosition.z;
	}

	internal void FireDeathTargets( GameObject corpse )
	{
		if ( !Map.IsValid() ) return;
		// The map can still address the boss after sandbox clears its corpse.
		GameObject.SetParent( Map.GameObject, true );
		Fire( Map.BuildOutput( "n_dead", Maps.UseType.On ), corpse, 1 );
	}

	public override void TurnOff( GameObject activator = null )
	{
		if ( !Networking.IsHost || !Map.IsValid() || Map.Find( "n_ending" ) is not Maps.MovementTrigger trigger ) return;
		var target = Enemy.IsValid() ? Enemy : Scene.GetAllComponents<PlayerController>().FirstOrDefault()?.GameObject;
		if ( target.IsValid() ) trigger.Touch( target );
	}
}
