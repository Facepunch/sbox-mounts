using System;

namespace Source1.JabroniBrawl;

[Hide]
public sealed class SonarRing : Component
{
	const int Segments = 64;
	const float StartRadius = 10;
	const float Width = 8;
	LineRenderer _beam;
	float _radius;
	TimeSince _age;

	internal static void Draw( Vector3 origin, float radius )
	{
		var go = new GameObject( false, "Jabroni Sonar ring" ) { NetworkMode = NetworkMode.Never, WorldPosition = origin };
		var beam = MountedEffects.AddBeam( go, "sprites/laserbeam", Mount.GameId );
		if ( !beam.IsValid() )
		{
			go.Destroy();
			return;
		}
		beam.Width = Width;
		var ring = go.AddComponent<SonarRing>();
		ring._beam = beam;
		ring._radius = radius;
		go.Enabled = true;
	}

	protected override void OnStart() => _age = 0;

	protected override void OnUpdate()
	{
		if ( _age >= 1 )
		{
			GameObject.Destroy();
			return;
		}

		var center = WorldPosition;
		var radius = float.Lerp( StartRadius, _radius, _age );
		_beam.Color = Color.White.WithAlpha( (1 - (float)_age) * (24f / 255) );
		var points = _beam.VectorPoints;
		points.Clear();
		for ( var i = 0; i <= Segments; i++ )
		{
			var angle = i * (MathF.Tau / Segments);
			points.Add( center + new Vector3( MathF.Cos( angle ), MathF.Sin( angle ), 0 ) * radius );
		}
	}
}
