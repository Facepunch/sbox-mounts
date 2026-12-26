using System;
using Point = Descent.RetailMine.Point;

namespace Descent;

public sealed partial class DescentLevel
{
	// Three independent OBJ_LIGHT slots per station (MAX_ROBOT_CENTERS=20).
	// OBJECT.C moves the newly created light after the player, marks it
	// when lifeleft < 0, then deletes it at the start of the next tick.
	int[] _lightEnd;
	int[] _morphEnd;
	int _morphDuration, _morphLight;
	ulong _lightMask;
	LightView _lightView;
	int _viewFrame;

	void SetLights( ulong mask )
	{
		_lightMask = mask;
		if ( _network.IsValid() ) _network.GeneratorLights = mask;
	}

	void ExpireLights()
	{
		if ( _lightMask == 0 || _lightEnd == null ) return;
		ulong mask = _lightMask;
		for ( int i = 0; i < _lightEnd.Length; i++ )
			if ( SimulationTicks >= _lightEnd[i] ) mask &= ~(1UL << i);
		if ( mask != _lightMask ) SetLights( mask );
	}

	void SyncMorphLights()
	{
		if ( Networking.IsHost && _network.IsValid() && _morphEnd != null )
		{
			var flashes = _network.MorphLights;
			for ( int i = 0; i < _morphEnd.Length; i++ )
			{
				if ( _morphEnd[i] == 0 ) continue;
				int value = MorphIntensity( i );
				if ( value > 0 )
				{
					if ( !flashes.TryGetValue( i, out var old ) || value != old ) flashes[i] = value;
				}
				else { flashes.Remove( i ); _morphEnd[i] = 0; }
			}
		}
	}

	// RENDER.C sets the viewer before building the render list and lighting
	// alternate vertices. The seated camera follows StepFlight after Update.
	void DrawGeneratorLights()
	{
		_viewFrame++;
		var camera = Scene.Camera;
		if ( !camera.IsValid() ) { _lightView?.ClearModelLights(); return; }
		var view = camera.View;
		var eye = LocalPoint( view.Position );
		// ProjectionMatrix is the default frustum even when a custom
		// projection overrides it. Use the one actually sent to the renderer.
		var projection = camera.CustomProjectionMatrix ?? camera.ProjectionMatrix;
		if ( camera.Orthographic || projection.M11 <= 0 || projection.M22 <= 0 )
		{
			_lightView?.ClearModelLights();
			_lightView?.ClearFaces();
			return;
		}
		if ( _lightView == null )
		{
			int start = Mine.FindSegment( eye );
			if ( start < 0 ) return;
			_lightView = new LightView( this, start );
		}
		_lightView.Draw( eye, WorldRotation.Inverse * view.Rotation, projection.M11, projection.M22, _viewFrame & 1, -projection.M23 );
	}

	// FUELCEN.C creates a VCLIP_MORPHING fireball after object movement.
	// Its light is independent of the station clock and the spawned robot.
	void BeginMorphLight( int i )
	{
		if ( _morphEnd == null )
		{
			_morphEnd = new int[_makers.Length];
			_morphDuration = (int)(_pig.ClipFrame( MorphClip, 0 ).Duration * 65536);
			_morphLight = (int)(_pig.ClipLight( MorphClip ) * 65536);
		}
		_morphEnd[i] = SimulationTicks + _morphDuration / MineClock.Frame;
	}

	int MorphIntensity( int i )
	{
		if ( !Networking.IsHost )
			return _network.IsValid() && _network.MorphLights.TryGetValue( i, out int light ) ? light : 0;
		if ( _morphEnd == null || _morphEnd[i] == 0 ) return 0;
		int ticks = _morphEnd[i] - SimulationTicks;
		if ( ticks <= 0 ) return 0;
		int left = ticks * MineClock.Frame;
		return (int)((((long)left << 16) / _morphDuration * _morphLight) >> 16);
	}

	// RENDER.C build_segment_list and LIGHTING.C set_dynamic_light. Keep
	// the previous half of the vertex values, even across a visibility change.
	sealed partial class LightView : IDisposable
	{
		readonly DescentLevel _level;
		readonly RetailMine _mine;
		readonly int _depth;
		readonly int _perspective;
		readonly int[] _segDepth = new int[500];
		readonly Texture _texture;
		readonly float[] _light;
		readonly bool[] _seen;
		readonly int[] _vertices, _index, _sum;
		readonly int[] _list = new int[500];
		readonly Window[] _windows = new Window[500];
		readonly bool[] _processed = new bool[500];
		int _start = -1, _litCount;
		Point _eye, _right, _up, _forward;
		struct Window { internal int Left, Top, Right, Bottom; }

		internal LightView( DescentLevel level, int start )
		{
			_start = start;
			_level = level;
			_mine = level.Mine;
			_depth = GameMount.Current.LightDepth;
			_perspective = GameMount.Current.PerspectiveDepth;
			_index = new int[_mine.Segments.Length];
			_vertices = new int[_mine.Points.Length];
			_sum = new int[_vertices.Length];
			_seen = new bool[_vertices.Length];
			_light = new float[(_vertices.Length + 255) & ~255];
			_texture = Texture.Create( 256, _light.Length / 256, ImageFormat.R32F ).WithName( "Descent dynamic light" )
				.WithData( _light ).Finish();
			_header = 3 * _index.Length;
			_polygons = new Vector4[(_header + Math.Min( _list.Length, _index.Length ) * 12 * 8 * 2 + 255) & ~255];
			_faces = Texture.Create( 256, _polygons.Length / 256, ImageFormat.RGBA32323232F ).WithName( "Descent clipped lighting" )
				.WithData( _polygons ).Finish();
			level._materials.BindLights( _texture, _faces );
		}
		public void Dispose()
		{
			ClearModelLights();
			_faces.Dispose();
			_texture.Dispose();
		}

		internal void Draw( Point eye, Rotation view, float xScale, float yScale, int parity, float offsetY = 0 )
		{
			_start = _mine.FindSegment( eye, _start );
			if ( _start < 0 ) { ClearModelLights(); ClearFaces(); return; }
			var previousEye = _eye;
			var previousUp = _up;
			var previousLook = _look;
			var previousRight = _right;
			var previousForward = _forward;
			_eye = eye;
			// SETUP.ASM and MATRIX.ASM normalize the largest axis to one.
			// At the DOS projection (4/3,16/9) this gives 49152,65536,36864.
			float scale = 65536f / MathF.Max( 1, MathF.Max( xScale, yScale ) );
			_right = Point.FromWorldAxes( view.Right * 65536 ).Scale( (int)MathF.Round( xScale * scale ) );
			_up = Point.FromWorldAxes( view.Up * 65536 ).Scale( (int)MathF.Round( yScale * scale ) );
			_look = Point.FromWorldAxes( view.Forward * 65536 );
			_forward = _look.Scale( (int)MathF.Round( scale ) );
			if ( offsetY != 0 ) _up += _forward.Scale( (int)MathF.Round( offsetY * 65536 ) );
			int count = Visible(), n = 0;
			Array.Clear( _seen );
			for ( int i = 0; i < count; i++ )
				foreach ( int v in _mine.Segments.Span[_list[i]].Vertices.Span )
					if ( !_seen[v] ) { _seen[v] = true; _vertices[n++] = v; }

			for ( int i = parity; i < n; i += 2 ) _sum[_vertices[i]] = 0;
			// LIGHTING.C apply_light. Even the last nonzero morph sample
			// at 64 Hz is 10/64, above the dim-source threshold of 1/8.
			void Apply( Point source, int intensity, int copies = 1 )
			{
				for ( int j = parity; j < n; j += 2 )
				{
					int v = _vertices[j];
					int d = (source - _mine.Points.Span[v]).QuickLength();
					if ( d < intensity * 64 ) _sum[v] += copies * (int)(((long)intensity << 16) / Math.Max( 4 * 65536, d ));
				}
			}
			for ( int i = 0; i < _mine.Generators.Length; i++ )
			{
				int bits = (int)(_level._lightMask >> (3 * i)) & 7;
				int seg = _mine.Generators.Span[i].Segment;
				if ( _index[seg] < 0 ) continue;
				int flash = _level.MorphIntensity( i );
				if ( bits == 0 && flash == 0 ) continue;
				var center = _mine.Center( seg );
				if ( flash > 0 ) Apply( center, flash );
				if ( bits == 0 ) continue;
				var corner = _mine.Points.Span[_mine.Segments.Span[seg].Vertices.Span[0]];
				Apply( center + (corner - center).Scale( 32768 ), 8 * 65536, (bits & 1) + ((bits >> 1) & 1) + (bits >> 2) );
			}
			bool dim = false;
			void Illuminate( Vector3 position, ref int hint, int intensity )
			{
				if ( intensity <= 0 ) return;
				var point = _level.LocalPoint( position );
				hint = _mine.FindSegment( point, hint );
				if ( hint < 0 || _index[hint] < 0 ) return;
				if ( intensity > 8192 ) { Apply( point, intensity ); return; }
				// LIGHTING.C dim lights use all eight vertices of the emitter's
				// segment and the squared quarter-distance, including the held half.
				dim = true;
				foreach ( int v in _mine.Segments.Span[hint].Vertices.Span )
				{
					long d = (point - _mine.Points.Span[v]).QuickLength() / 4;
					d = d * d >> 16;
					if ( d < intensity * 64 ) _sum[v] += (int)(((long)intensity << 16) / Math.Max( 4 * 65536, d ));
				}
			}
			foreach ( var r in _level.Scene.GetAllComponents<MineGeneratedRobot>() )
				if ( r.Level == _level ) Illuminate( r.WorldPosition, ref r.LightSegment, 32768 );
			foreach ( var r in _level.Scene.GetAllComponents<MineRobot>() )
				if ( r.Level == _level ) Illuminate( r.WorldPosition, ref r.LightSegment, 32768 );
			var pig = _level._pig;
			// The stock flashlight toggles the SpotLight on both owner and proxies.
			// Use the mine's actual portals and transparent pixels, not a second
			// light on every face or a second simulated projectile.
			foreach ( var beam in _level.Scene.GetAllComponents<SpotLight>() )
			{
				if ( !beam.Active || !IsFlashlight( beam ) ) continue;
				var hit = _level.TraceMine( beam.WorldPosition, beam.WorldPosition + beam.WorldRotation.Forward * beam.Radius,
					0, TraceMode.Projectile, _start );
				if ( hit.Blocked && hit.WallSegment >= 0 && _index[hit.WallSegment] >= 0 )
					Apply( _level.LocalPoint( hit.Position ), (int)(pig.WeaponLight( 9 ) * 2 * 65536) );
			}
			foreach ( var item in _level.Scene.GetAllComponents<PyroPickup>() )
				if ( item.Level == _level && item.Active && !item.Taken )
					Illuminate( item.WorldPosition, ref item.LightSegment, pig.PickupLight( item.Kind ) );
			foreach ( var shot in _level.Scene.GetAllComponents<DescentShot>() )
				if ( shot.Active && shot.LightOwner == _level && shot.InCurrentMine )
					Illuminate( shot.WorldPosition, ref shot.LightSegment, (int)(pig.WeaponLight( shot.WeaponIndex ) * 65536) );
			if ( _level.Scene.GetComponent<DescentVisuals>() is { } effects )
			{
				var generation = _level.ShotGeneration;
				float now = Time.Now;
				foreach ( var clip in effects.ActiveClips )
				{
					if ( !clip.IsValid() || (clip.LightGeneration != Guid.Empty && clip.LightGeneration != generation) ) continue;
					int intensity = clip.MineIntensity( pig, now );
					if ( intensity <= 0 ) continue;
					Illuminate( clip.WorldPosition, ref clip.LightSegment, intensity );
					if ( clip.LightSegment >= 0 ) clip.LightGeneration = generation;
				}
			}
			bool changed = false;
			for ( int i = dim ? 0 : parity; i < n; i += dim ? 1 : 2 )
			{
				int v = _vertices[i], sum = _sum[v];
				if ( _light[v] == sum ) continue;
				if ( _light[v] != 0 ) _litCount--;
				if ( sum != 0 ) _litCount++;
				_light[v] = sum;
				changed = true;
			}
			UpdateModelLights( count );
			LightObjects();
			if ( changed ) _texture.Update<float>( _light, 0, 0, 256, _light.Length / 256 );
			DrawFaces( count, changed || previousEye != eye || previousUp != _up || previousLook != _look ||
				previousRight != _right || previousForward != _forward );
		}

		int Visible()
		{
			Array.Fill( _index, -1 );
			Array.Clear( _processed );
			_list[0] = _start;
			_index[_start] = 0;
			_windows[0] = new() { Right = 319, Bottom = 199 };
			int count = 1;
			Span<int> sides = stackalloc int[6];
			Span<Window> bounds = stackalloc Window[6];
			for ( int depth = 0; depth < _depth; depth++ )
			{
				int end = count;
				bool work = false;
				for ( int p = 0; p < end; p++ )
				{
					if ( _processed[p] ) continue;
					work = _processed[p] = true;
					int s = _list[p], n = 0;
					for ( int side = 0; side < 6; side++ )
					{
						if ( _mine.GetSide( s, side ).Child < 0 || !_level.RenderPast( s, side ) ) continue;
						if ( Project( s, side, _windows[p], out bounds[side] ) ) sides[n++] = side;
					}
					Sort( s, sides[..n] );
					for ( int k = 0; k < n; k++ )
					{
						int side = sides[k], child = _mine.GetSide( s, side ).Child, r = _index[child];
						var w = bounds[side];
						if ( w.Left > w.Right || w.Top > w.Bottom ) continue;
						if ( r < 0 )
						{
							_index[child] = count;
							_segDepth[count] = depth;
							_windows[count] = w;
							_list[count++] = child;
							if ( count == 500 ) return count;
							continue;
						}
						ref var old = ref _windows[r];
						if ( w.Left >= old.Left && w.Right <= old.Right && w.Top >= old.Top && w.Bottom <= old.Bottom ) continue;
						old.Left = Math.Min( old.Left, w.Left );
						old.Right = Math.Max( old.Right, w.Right );
						old.Top = Math.Min( old.Top, w.Top );
						old.Bottom = Math.Max( old.Bottom, w.Bottom );
						_processed[r] = false;
					}
				}
				if ( !work ) break;
			}
			return count;
		}

		bool Project( int s, int side, Window parent, out Window w )
		{
			int l = int.MaxValue, t = int.MaxValue, r = int.MinValue, b = int.MinValue;
			bool projected = true, front = false;
			for ( int j = 0; j < 4; j++ )
			{
				var delta = _mine.Points.Span[_mine.Corner( s, side, j )] - _eye;
				int z = delta.Dot( _forward );
				if ( z >= 0 ) front = true;
				if ( z <= 0 ) { projected = false; continue; }
				long x = ((long)delta.Dot( _right ) * 160 << 16) / z, y = ((long)delta.Dot( _up ) * 100 << 16) / z;
				if ( Math.Abs( x ) > int.MaxValue || Math.Abs( y ) > int.MaxValue ) { projected = false; continue; }
				int px = 160 + (int)(x >> 16), py = 100 + (int)(-y >> 16);
				l = Math.Min( l, px ); r = Math.Max( r, px ); t = Math.Min( t, py ); b = Math.Max( b, py );
			}
			w = parent;
			if ( !projected ) return front;
			if ( l >= parent.Right || r <= parent.Left || t >= parent.Bottom || b <= parent.Top ) w.Left = w.Right + 1;
			else
			{
				w.Left = Math.Max( parent.Left, l ); w.Right = Math.Min( parent.Right, r );
				w.Top = Math.Max( parent.Top, t ); w.Bottom = Math.Min( parent.Bottom, b );
			}
			return true;
		}

		void Sort( int s, Span<int> sides )
		{
			for ( int pass = 0; pass < sides.Length; pass++ )
			{
				bool swapped = false;
				for ( int i = 0; i < sides.Length - 1; i++ )
					for ( int j = i + 1; j < sides.Length; j++ )
					{
						int a = sides[i], b = sides[j], u = -1, v = -1;
						for ( int m = 0; m < 4; m++ )
							for ( int k = 0; k < 4; k++ )
							{
								int vertex = _mine.Corner( s, a, m );
								if ( vertex != _mine.Corner( s, b, k ) ) continue;
								u = v; v = vertex;
							}
						if ( u < 0 || !Behind( s, a, u, v ) || Behind( s, b, u, v ) ) continue;
						sides[i] = b; sides[j] = a;
						swapped = true;
					}
				if ( !swapped ) break;
			}
		}

		bool Behind( int s, int side, int u, int v )
		{
			int child = _mine.GetSide( s, side ).Child;
			for ( int i = 0; i < 6; i++ )
			{
				var face = _mine.GetSide( child, i );
				if ( face.Child == s ) continue;
				int matches = 0;
				for ( int j = 0; j < 4; j++ )
				{
					int id = _mine.Corner( child, i, j );
					if ( id == u || id == v ) matches++;
				}
				if ( matches != 2 ) continue;
				var planes = face.Planes;
				var delta = _eye - _mine.Points.Span[_mine.Corner( child, i, planes.Shape == RetailMine.Shape.Split13 ? 1 : 0 )];
				return delta.Dot( planes.First ) < 0 || delta.Dot( planes.Second ) < 0;
			}
			return false;
		}
	}
}
