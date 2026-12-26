using System;
using System.Collections.Generic;
using Sandbox;

namespace Mgs2Tanker;

/// <summary>One depth-tested batch of windblown drops around the active camera.</summary>
public sealed class TankerRain : Component
{
	const int Count = 5400;
	const float Span = 880;
	readonly Vector3[] _centres = new Vector3[Count];
	readonly Vertex[] _vertices = new Vertex[Count * 12];
	readonly Dictionary<(int, int), float> _cover = new();
	SceneDynamicObject _rain;
	Vector3 _drift;

	protected override void OnEnabled()
	{
		var random = new System.Random( 938 );
		for ( int i = 0; i < Count; i++ )
			_centres[i] = new Vector3( random.NextSingle(), random.NextSingle(), random.NextSingle() ) * Span;
	}

	protected override void OnDisabled()
	{
		if ( _rain.IsValid() ) _rain.Delete();
		_cover.Clear();
	}

	// Cache the first solid surface seen from above. A moving camera should
	// reveal rain outside a canopy while the deck under it stays clear.
	float Surface( Vector3 p )
	{
		const int cell = 16;
		int x = (int)MathF.Floor( p.x / cell ), y = (int)MathF.Floor( p.y / cell );
		if ( _cover.TryGetValue( (x, y), out float height ) ) return height;
		var top = new Vector3( (x + 0.5f) * cell, (y + 0.5f) * cell, 2200 );
		var hit = Scene.Trace.Ray( top, top.WithZ( -756 ) ).IgnoreDynamic().IgnoreKeyframed().WithoutTags( "trigger" ).Run();
		return _cover[(x, y)] = hit.EndPosition.z;
	}

	static float Wrap( float x ) => x - Span * MathF.Floor( x / Span + 0.5f );

	protected override void OnUpdate()
	{
		if ( Scene.Camera is not { } camera ) return;
		if ( !_rain.IsValid() )
		{
			var material = Material.Create( "mgs2tanker/rain.vmat", "line", true );
			material.Set( "Color", Texture.White );
			material.Set( "AmbientOcclusion", Texture.White );
			_rain = new SceneDynamicObject( Scene.SceneWorld ) { Material = material, Transform = global::Transform.Zero };
			_rain.Flags.IsOpaque = false;
			_rain.Flags.IsTranslucent = true;
			_rain.Flags.CastShadows = false;
		}

		var eye = camera.WorldPosition;
		var forward = camera.WorldRotation.Forward;
		var velocity = new Vector3( 68, -121, -525 );
		_drift += velocity * Time.Delta;
		_drift = new Vector3( Wrap( _drift.x ), Wrap( _drift.y ), Wrap( _drift.z ) );
		int used = 0;
		for ( int i = 0; i < Count; i++ )
		{
			var d = _centres[i] + _drift - eye;
			d = new Vector3( Wrap( d.x ), Wrap( d.y ), Wrap( d.z ) );
			float depth = Vector3.Dot( forward, d );
			if ( depth < 28 || d.Length > 430 ) continue;
			var tip = eye + d;
			float floor = Surface( tip );
			float fade = Math.Clamp( (430 - d.Length) / 115, 0, 1 ) * Math.Min( 1, (depth - 28) / 35 );
			if ( tip.z <= floor )
			{
				// Keep impacts attached to the deck while the drop continues below it.
				float age = (floor - tip.z) / -velocity.z;
				if ( age > 0.078f || depth > 225 ) continue;
				var at = tip - velocity * age;
				var hit = Scene.Trace.Ray( at + Vector3.Up * 3, at - Vector3.Up * 3 )
					.IgnoreDynamic().IgnoreKeyframed().WithoutTags( "trigger" ).Run();
				if ( !hit.Hit || hit.Normal.z < 0.7f ) continue;
				float t = age / 0.078f;
				var rise = Vector3.Up * (0.3f + 6 * t * (1 - t));
				var spray = new Color32( 161, 197, 209, (byte)(65 * fade * (1 - t)) );
				var side = camera.WorldRotation.Right;
				for ( int sign = -1; sign <= 1; sign += 2 )
				{
					var p = hit.EndPosition + side * (sign * t * 2.2f);
					Streak( ref used, p, p + rise + side * (sign * 0.85f), side * 0.32f, spray );
				}
				continue;
			}
			var tail = tip - velocity * (0.024f + (i % 7) * 0.003f);
			var width = Vector3.Cross( d, velocity ).Normal * (0.045f + depth * 0.00188f);
			var tint = new Color32( 154, 190, 202, (byte)((13 + i % 22) * fade) );
			Streak( ref used, tip, tail, width, tint );
		}
		_rain.Bounds = BBox.FromPositionAndSize( eye, Span + 60 );
		_rain.Init( Graphics.PrimitiveType.Triangles );
		if ( used != 0 ) _rain.AddVertex( new Span<Vertex>( _vertices, 0, used ) );
	}

	// A narrow fading ribbon avoids dotted streaks at subpixel widths.
	void Streak( ref int used, Vector3 tip, Vector3 tail, Vector3 side, Color32 tint )
	{
		var clear = new Color32( 96, 133, 151, 0 );
		var a = new Vertex( tip - side, Vector4.Zero, tint );
		var b = new Vertex( tip + side, Vector4.Zero, tint );
		var c = new Vertex( tail + side * 0.65f, Vector4.Zero, clear );
		var d = new Vertex( tail - side * 0.65f, Vector4.Zero, clear );
		_vertices[used++] = a;
		_vertices[used++] = b;
		_vertices[used++] = c;
		_vertices[used++] = a;
		_vertices[used++] = c;
		_vertices[used++] = d;
	}
}
