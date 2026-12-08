namespace Source1;

/// <summary>Draws a Source rope span, simulating its nodes when an endpoint can move or the cable collides.</summary>
[Title( "Source Map Cable" )]
[Category( "Source 1" )]
public sealed class SourceMapCable : Component, Component.ExecuteInEditor
{
	[Property] public List<Vector3> LocalPoints { get; set; }
	[Property] public bool Dangling { get; set; }
	internal bool StartReleased { get; set; }
	internal bool EndReleased { get; set; }
	bool EndFree => Dangling || EndReleased;
	[Property] public bool Barbed { get; set; }
	[Property] public bool Collide { get; set; }
	[Property] public bool NoWind { get; set; }
	[Property] public SourceMapWind MapWind { get; set; }
	[Property] public float RestLength { get; set; }
	[Property] public int? ResizeSlack { get; set; }
	[Property] public int NodeCount { get; set; } = 5;
	[Property] public int Subdivision { get; set; } = 2;
	[Property] public GameObject StartAnchor { get; set; }
	[Property] public GameObject EndAnchor { get; set; }
	[Property] public Vector3 StartOffset { get; set; }
	[Property] public Vector3 EndOffset { get; set; }

	const float Step = 1f / 50;
	const int MaxCatchUpSteps = 6;
	Vector3[] nodes, previous;
	List<Vector3> renderNodes;
	Vector3 lastStart, lastEnd;
	float remainder;
	float? resizedLength;
	Vector3 impulse;
	bool settling;
	float nextGust, gustStart, gustDuration, nextWindCheck;
	Vector3 gust, wind;
	int contactMask, contacts;
	bool nearView;
	private Transform? lastTransform;
	private LineRenderer line;

	protected override void OnEnabled()
	{
		if ( Application.IsDedicatedServer ) return;
		line = GetComponent<LineRenderer>();
		nodes = null;
		remainder = 0;
		resizedLength = null;
		impulse = Vector3.Zero;
		settling = nearView = false;
		contactMask = contacts = 0;
		wind = gust = Vector3.Zero;
		gustDuration = nextWindCheck = 0;
		nextGust = Time.Now + Game.Random.Float( 1, 3 );
		lastTransform = null;
	}

	protected override void OnUpdate()
	{
		if ( !Application.IsDedicatedServer ) UpdatePoints();
	}

	internal void SetImpulse( Vector3 force )
	{
		impulse = force;
		settling |= force != Vector3.Zero;
	}

	private void UpdatePoints()
	{
		var transform = WorldTransform;
		if ( !line.IsValid() || LocalPoints is not { Count: >= 2 } ) return;
		wind = SampleWind( transform );
		settling |= wind != Vector3.Zero;
		if ( settling || EndFree || StartReleased || Collide || StartAnchor.IsValid() || EndAnchor.IsValid() )
		{
			UpdateSimulation( transform );
			return;
		}
		if ( lastTransform == transform ) return;
		if ( Barbed )
		{
			int count = System.Math.Clamp( NodeCount, 2, 10 );
			renderNodes = new List<Vector3>( count );
			for ( int i = 0; i < count; ++i )
				renderNodes.Add( transform.PointToWorld( SamplePath( i / (count - 1f) ) ) );
			DrawBarbs();
		}
		else line.VectorPoints = LocalPoints.Select( point => transform.PointToWorld( point ) ).ToList();
		lastTransform = transform;
	}

	Vector3 SampleWind( Transform transform )
	{
		if ( NoWind || (NodeCount == 2 && !StartReleased && !EndFree) ) return Vector3.Zero;
		float now = Time.Now;
		if ( now >= nextWindCheck )
		{
			nextWindCheck = now + 0.25f;
			var camera = Scene.Camera;
			nearView = false;
			if ( camera.IsValid() )
			{
				var a = nodes is null ? transform.PointToWorld( LocalPoints[0] ) : nodes[0];
				var b = nodes is null ? transform.PointToWorld( LocalPoints[^1] ) : nodes[^1];
				var view = camera.WorldPosition;
				nearView = (new Line( a, b ).ClosestPoint( view ) - view).LengthSquared < 1000 * 1000;
			}
		}
		if ( !nearView || contacts >= System.Math.Clamp( NodeCount, 2, 10 ) / 2 ) return Vector3.Zero;
		if ( MapWind.IsValid() && MapWind.Velocity != Vector3.Zero ) return MapWind.Velocity * 10;
		if ( now >= nextGust )
		{
			gustStart = now;
			gustDuration = Game.Random.Float( 2, 3 );
			nextGust = now + Game.Random.Float( 3, 4 );
			gust = Game.Random.VectorInCube().Normal * Game.Random.Float( -50, 50 );
		}
		float age = now - gustStart;
		return age < gustDuration ? gust * (1 - System.MathF.Cos( System.MathF.PI * age / gustDuration )) : Vector3.Zero;
	}

	Vector3 SamplePath( float t )
	{
		float sample = t * (LocalPoints.Count - 1);
		int lower = (int)sample;
		return Vector3.Lerp( LocalPoints[lower], LocalPoints[System.Math.Min( lower + 1, LocalPoints.Count - 1 )], sample - lower );
	}

	void DrawBarbs()
	{
		// Source backtracks along each spline to fold the strip into barbs.
		if ( line.VectorPoints == renderNodes || line.VectorPoints is null )
			line.VectorPoints = new List<Vector3>( (renderNodes.Count - 1) * 4 + 1 );
		var points = line.VectorPoints;
		points.Clear();
		for ( int i = 0; i < renderNodes.Count - 1; ++i )
		{
			var a = renderNodes[System.Math.Max( i - 1, 0 )];
			var b = renderNodes[i];
			var c = renderNodes[i + 1];
			var d = renderNodes[System.Math.Min( i + 2, renderNodes.Count - 1 )];
			points.Add( b );
			points.Add( Vector3.CatmullRomSpline( a, b, c, d, 1.5f ) );
			points.Add( Vector3.CatmullRomSpline( a, b, c, d, -0.5f ) );
			points.Add( Vector3.CatmullRomSpline( a, b, c, d, 0.5f ) );
		}
		points.Add( renderNodes[^1] );
	}

	void UpdateSimulation( Transform transform )
	{
		var start = StartAnchor.IsValid() ? StartAnchor.WorldTransform.PointToWorld( StartOffset ) : transform.PointToWorld( LocalPoints[0] );
		var end = EndAnchor.IsValid() ? EndAnchor.WorldTransform.PointToWorld( EndOffset ) : transform.PointToWorld( LocalPoints[^1] );
		if ( Dangling && !EndAnchor.IsValid() && LocalPoints[^1] == LocalPoints[0] )
			end = start;
		int count = System.Math.Clamp( NodeCount, 2, 10 );
		float scale = System.MathF.Abs( transform.Scale.x );
		bool pinned = !EndFree && !StartReleased;
		bool resize = ResizeSlack.HasValue && nodes is not null && (start != lastStart || end != lastEnd) && scale > 0;
		float chord = pinned || resize ? start.Distance( end ) : 0;
		if ( resize )
		{
			// Source adds slack when resizing the rope, then again when setting the spring lengths.
			resizedLength = System.MathF.Max( 0, (int)(chord / scale) + 2f * ResizeSlack.Value - 100 );
		}
		float length = (resizedLength ?? RestLength) * scale;
		float spacing = System.MathF.Max( length, pinned ? chord : 0 ) / (count - 1);
		if ( nodes?.Length != count )
		{
			nodes = new Vector3[count];
			previous = new Vector3[count];
			nodes[0] = previous[0] = lastStart = start;
			lastEnd = end;
			var startShift = start - transform.PointToWorld( LocalPoints[0] );
			var endShift = end - transform.PointToWorld( LocalPoints[^1] );
			// Start in the hanging pose. Sweep each link as it is laid out so it cannot start through a floor.
			for ( int i = 1; i < count; ++i )
			{
				float t = i / (count - 1f);
				var position = Dangling ? start + Vector3.Down * (i * spacing)
					: transform.PointToWorld( SamplePath( t ) ) + Vector3.Lerp( startShift, endShift, t );
				previous[i] = nodes[i] = Collide && (Dangling || i < count - 1) ? Sweep( nodes[i - 1], position ) : position;
			}
			line.SplineInterpolation = Barbed ? 1 : Subdivision + 1;
			renderNodes = new List<Vector3>( nodes );
			line.VectorPoints = Barbed ? new List<Vector3>( (count - 1) * 4 + 1 ) : renderNodes;
		}
		remainder += Time.Delta.Clamp( 0, MaxCatchUpSteps * Step );
		int steps = (int)(remainder / Step);
		for ( int i = 1; i <= steps; ++i )
		{
			float t = i / (float)steps;
			var a = Vector3.Lerp( lastStart, start, t );
			var b = Vector3.Lerp( lastEnd, end, t );
			if ( pinned && !Collide && length <= chord )
			{
				// No spare length between the pins. The straight chord satisfies every link.
				for ( int j = 0; j < count; ++j )
					(previous[j], nodes[j]) = (nodes[j], Vector3.Lerp( a, b, j / (count - 1f) ));
				impulse = Vector3.Zero;
			}
			else Simulate( a, b, spacing );
		}
		remainder -= steps * Step;
		if ( steps > 0 ) (lastStart, lastEnd) = (start, end);
		if ( settling && steps > 0 && impulse == Vector3.Zero && wind == Vector3.Zero )
		{
			settling = false;
			for ( int i = 0; i < count; ++i )
				settling |= (nodes[i] - previous[i]).LengthSquared > 0.000001f;
			lastTransform = transform;
		}
		DrawSimulation( start, end, spacing, remainder / Step );
	}

	void DrawSimulation( Vector3 start, Vector3 end, float spacing, float fraction )
	{
		int count = nodes.Length;
		for ( int i = 0; i < count; ++i )
			renderNodes[i] = Vector3.Lerp( previous[i], nodes[i], fraction );
		if ( !StartReleased ) renderNodes[0] = start;
		if ( !EndFree ) renderNodes[^1] = end;
		if ( !Collide && StartReleased != EndFree )
		{
			// Remove visible stretch from the free end without feeding it back into the swing velocity.
			int direction = EndFree ? 1 : -1;
			int anchor = EndFree ? 0 : count - 1;
			for ( int j = 1; j < count; ++j )
			{
				int i = anchor + j * direction;
				var delta = renderNodes[i] - renderNodes[i - direction];
				if ( delta.LengthSquared > spacing * spacing )
					renderNodes[i] = renderNodes[i - direction] + delta.Normal * spacing;
			}
		}
		if ( Barbed ) DrawBarbs();
		else line.VectorPoints = renderNodes;
	}

	void Simulate( Vector3 start, Vector3 end, float spacing )
	{
		int firstFree = StartReleased ? 0 : 1;
		int freeEnd = EndFree ? nodes.Length : nodes.Length - 1;
		var gravityStep = Vector3.Down * (1500 * Step * Step * 0.5f);
		var airStep = gravityStep + wind * (Step * Step * 0.5f);
		for ( int i = 0; i < nodes.Length; ++i )
		{
			var position = nodes[i];
			nodes[i] += (position - previous[i]) * 0.98f + ((contactMask & (1 << i)) == 0 ? airStep : gravityStep);
			previous[i] = position;
		}
		if ( impulse != Vector3.Zero )
		{
			// Source decays the impulse once per node, including locked endpoints.
			for ( int i = 0; i < nodes.Length; ++i )
			{
				nodes[i] += impulse * (20 * Step * Step * 0.5f);
				impulse *= 0.95f;
			}
			if ( impulse.LengthSquared < 0.000001f ) impulse = Vector3.Zero;
		}
		float limitSquared = spacing * spacing;
		for ( int pass = 0; pass < 3; ++pass )
		{
			for ( int i = 1; i < nodes.Length; ++i )
			{
				var delta = nodes[i] - nodes[i - 1];
				float squared = delta.LengthSquared;
				if ( squared <= limitSquared ) continue;
				var correction = delta * (0.5f - 0.5f * spacing / System.MathF.Sqrt( squared ));
				nodes[i - 1] += correction;
				nodes[i] -= correction;
			}
			if ( !StartReleased ) nodes[0] = start;
			if ( !EndFree ) nodes[^1] = end;
		}
		if ( Collide )
		{
			contactMask = contacts = 0;
			for ( int i = firstFree; i < freeEnd; ++i )
			{
				var desired = nodes[i];
				nodes[i] = Sweep( previous[i], desired );
				if ( nodes[i] == desired ) continue;
				contactMask |= 1 << i;
				++contacts;
			}
		}
	}

	Vector3 Sweep( Vector3 from, Vector3 to )
	{
		if ( from == to ) return to;
		var hit = Scene.Trace.Ray( from, to ).Size( 4 ).WithTag( "world" ).Run();
		if ( hit.StartedSolid ) return from;
		return hit.Hit ? hit.EndPosition + hit.Normal * 0.01f : to;
	}
}
