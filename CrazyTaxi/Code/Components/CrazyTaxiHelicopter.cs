namespace CrazyTaxi;

/// <summary>
/// The Arcade's helicopter. While a player is in its part of the city it flies to a spot ahead of and above them; when they
/// leave it goes home (FUN_0050B140 sets where it's going, FUN_0050A110 flies it: 1000 units ahead, 200 up). The game
/// takes it away between visits; here it waits at home with its rotor turning.
/// </summary>
public sealed class CrazyTaxiHelicopter : Component, Component.ExecuteInEditor
{
	[Property] public GameObject Rotor { get; set; }
	/// <summary>The dark spot on the ground under it.</summary>
	[Property] public GameObject Spot { get; set; }
	[Property] public Vector3 Home { get; set; }
	/// <summary>The four corners of its part of the city.</summary>
	[Property] public List<Vector2> Region { get; set; } = new();
	[Property] public float Ahead { get; set; }
	[Property] public float Above { get; set; }

	Vector3 _velocity;
	/// <summary>Heard up to 2000 units off (0x0059FCC8).</summary>
	readonly Effects.Loop _engine = new( 0x0411A9, 2000 );

	protected override void OnDisabled() => _engine.Stop();

	protected override void OnUpdate()
	{
		// 8225 of 65536 a tick (the constant part of its rotor's turn)
		if ( Rotor.IsValid() ) Rotor.LocalRotation = Rotation.FromYaw( Time.Now * 60 * 8225 / 65536f * 360 % 360 );
		Shade();
		if ( Scene.IsEditor ) return;
		_engine.From( Scene, WorldPosition );

		var target = Home;
		if ( Scene.Camera is { } camera && Inside( camera.WorldPosition ) )
			target = camera.WorldPosition + camera.WorldRotation.Forward.WithZ( 0 ).Normal * Ahead + Vector3.Up * Above;

		// Never closer to the ground than it hangs above a player
		var ground = Scene.Trace.Ray( target + Vector3.Up * 4000, target - Vector3.Up * 4000 ).WithoutTags( "player" ).Run();
		if ( ground.Hit && target != Home ) target.z = MathF.Max( target.z, ground.HitPosition.z + Above * 0.5f );

		var wanted = (target - WorldPosition).ClampLength( Ahead * 0.5f );
		var before = _velocity;
		_velocity = Vector3.Lerp( _velocity, wanted, (Time.Delta * 0.8f).Clamp( 0, 1 ) );
		WorldPosition += _velocity * Time.Delta;

		// Its nose is the model's -X; it leans the way it's being pushed
		var push = Time.Delta > 0 ? (_velocity - before) / Time.Delta : Vector3.Zero;
		var up = (Vector3.Up * 800 + push.ClampLength( 400 )).Normal;
		var nose = _velocity.WithZ( 0 ).Length > 40 ? _velocity.WithZ( 0 ).Normal : -WorldRotation.Forward.WithZ( 0 ).Normal;
		WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( -nose, up ), (Time.Delta * 2).Clamp( 0, 1 ) );
	}

	void Shade()
	{
		if ( !Spot.IsValid() ) return;
		var hit = Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Down * 20000 ).WithTag( "crazytaxi_ground" ).Run();
		Spot.Enabled = hit.Hit;
		if ( !hit.Hit ) return;
		// A tenth of a unit over the ground, and as that slopes (0x0134A2FC)
		var across = Vector3.Cross( hit.Normal, Vector3.Left ).Normal;
		Spot.WorldTransform = new Transform( hit.HitPosition + hit.Normal * 0.1f * 72 / 18.96f, Rotation.LookAt( across, hit.Normal ), Spot.WorldScale );
	}

	bool Inside( Vector3 p )
	{
		bool inside = false;
		for ( int i = 0, j = Region.Count - 1; i < Region.Count; j = i++ )
		{
			var a = Region[i]; var b = Region[j];
			if ( (a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x ) inside = !inside;
		}
		return inside;
	}
}
