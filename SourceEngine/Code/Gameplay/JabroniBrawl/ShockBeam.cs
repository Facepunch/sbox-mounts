using System;

namespace Source1.JabroniBrawl;

[Hide]
public sealed class ShockBeam : Component
{
	const int PointCount = 11;
	const float Duration = 0.25f;
	static readonly Color StartTint = new Color32( 51, 107, 147, 255 );
	static readonly Color EndTint = new Color32( 63, 74, 131, 255 );
	readonly List<LineRenderer> _arcs = [];
	Vector3 _start;
	Vector3 _end;
	Rotation _direction;
	TimeSince _age;

	internal static void Create( Vector3 start, Vector3 end )
	{
		var travel = end - start;
		if ( travel.LengthSquared <= 0 || Application.IsDedicatedServer ) return;

		var direction = Rotation.LookAt( travel.Normal );
		var muzzle = new Transform( start, direction );
		var impact = new Transform( end, Rotation.LookAt( -travel.Normal ) );
		MountedEffects.Spawn( "jb_shockrifle_beam_startglow", muzzle, Mount.GameId );
		MountedEffects.Spawn( "jb_shockrifle_beam_startsparks", muzzle, Mount.GameId );
		MountedEffects.Spawn( "jb_shockrifle_beam_endglow", impact, Mount.GameId );
		MountedEffects.Spawn( "jb_shockrifle_beam_endsparks", impact, Mount.GameId );

		var go = new GameObject( false, "Jabroni Shock Rifle beam" ) { NetworkMode = NetworkMode.Never };
		var beam = go.AddComponent<ShockBeam>();
		beam._start = start;
		beam._end = end;
		beam._direction = direction;
		for ( var i = 0; i < 4; i++ )
		{
			var arc = MountedEffects.AddBeam( go, $"effects/jb/shockrifle/shockrifle_beam{1 + i / 2}", Mount.GameId );
			if ( !arc.IsValid() ) continue;
			arc.Width = 12;
			arc.SplineInterpolation = 8;
			beam._arcs.Add( arc );
		}
		go.Enabled = true;
	}

	protected override void OnStart()
	{
		_age = 0;
		Draw( 0 );
	}

	protected override void OnUpdate()
	{
		var age = (float)_age;
		if ( age >= Duration )
		{
			GameObject.Destroy();
			return;
		}
		Draw( age / Duration );
	}

	void Draw( float progress )
	{
		var tint = Color.Lerp( StartTint, EndTint, progress ) * (1 - progress);
		for ( var i = 0; i < _arcs.Count; i++ )
		{
			var arc = _arcs[i];
			var points = arc.VectorPoints;
			points.Clear();
			var spin = (i * 0.25f - progress * Duration) * MathF.Tau;
			var side = _direction.Right * MathF.Cos( spin ) + _direction.Up * MathF.Sin( spin );
			for ( var p = 0; p < PointCount; p++ )
			{
				var along = p / (float)(PointCount - 1);
				var bulge = MathF.Sin( MathF.PI * along ) * (4 + 18 * progress);
				points.Add( Vector3.Lerp( _start, _end, along ) + side * bulge );
			}
			arc.Color = tint;
		}
	}
}
