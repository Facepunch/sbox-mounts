using System;

namespace Descent;

// Material identities use resolved PIG frames and TEXMERGE.C orientation. The owning
// level releases the dictionary on unload. Shared PIG pixels never change.
internal sealed class MineMaterials
{
	readonly GameMount _mount;
	Texture _dynamic, _faces;
	internal int FlashScale => _flash;
	internal void BindLights( Texture lights, Texture faces )
	{
		_dynamic = lights;
		_faces = faces;
		foreach ( var material in _materials.Values )
		{
			material.Set( "g_tDynamic", lights );
			material.Set( "g_tFaces", faces );
		}
	}
	readonly Dictionary<(int, int, int), Material> _materials = [];
	readonly Dictionary<int, int> _effects = [];
	// TEXMERGE.C expands each source separately. Share immutable 64x64
	// indices with hit tests, keyed by resolved PIG frame until mine unload.
	readonly Dictionary<int, byte[]> _samples = [];
	byte[] Texels( int bitmap )
	{
		if ( !_samples.TryGetValue( bitmap, out var texels ) )
			_samples[bitmap] = texels = _mount.Pig.DecodeBitmap( _mount.Pig.Bitmaps[bitmap] );
		return texels;
	}

	internal byte Sample( int texture, int pixel ) => Texels( Bitmap( texture ) )[pixel];
	readonly int[] _frames;
	readonly int[] _left;
	// EFFECTS.C initializes the clock once. reset_special_effects clears
	// one-shot bindings, but keeps frame_count and time_left across levels.
	internal ReadOnlyMemory<(int Frame, int Left)> SavePhases()
	{
		var phases = new (int, int)[_frames.Length];
		for ( int i = 0; i < phases.Length; i++ ) phases[i] = (_frames[i], _left[i]);
		return phases;
	}

	internal void RestorePhases( ReadOnlySpan<(int Frame, int Left)> phases )
	{
		if ( phases.Length != _frames.Length ) return;
		for ( int i = 0; i < phases.Length; i++ )
		{
			if ( _left[i] < 0 ) continue;
			var effect = _mount.Pig.Effect( i );
			var (frame, left) = phases[i];
			if ( (uint)frame < effect.Count && left >= 0 && left <= effect.Interval )
				(_frames[i], _left[i]) = (frame, left);
		}
	}
	internal bool Critical { get; set; }
	int _flash = 65536;
	int _white;
	internal void Flash( int scale, int white )
	{
		if ( scale == _flash && white == _white ) return;
		foreach ( var material in _materials.Values )
		{
			if ( scale != _flash ) material.Set( "g_flFlash", scale / 65536f );
			if ( white != _white ) material.Set( "g_flWhite", white );
		}
		_flash = scale;
		_white = white;
	}

	internal MineMaterials( GameMount mount )
	{
		_mount = mount;
		var pig = mount.Pig;
		_frames = new int[pig.EffectCount];
		_left = new int[pig.EffectCount];
		for ( int i = 0; i < _frames.Length; i++ )
		{
			var effect = pig.Effect( i );
			if ( effect.Texture < 0 || (effect.Flags & 4) != 0 || effect.Interval <= 0 ) { _left[i] = -1; continue; }
			if ( (effect.Flags & 1) == 0 ) _effects[effect.Texture] = i;
			_frames[i] = effect.Initial;
			_left[i] = effect.Interval;
		}
	}

	internal bool Animated( int texture, int overlay ) => _effects.ContainsKey( texture ) || _effects.ContainsKey( overlay & 16383 );
	internal void Tick( int delta )
	{
		for ( int i = 0; i < _frames.Length; i++ )
		{
			if ( _left[i] < 0 ) continue;
			_left[i] -= delta;
			if ( _left[i] >= 0 ) continue;
			var effect = _mount.Pig.Effect( i );
			while ( _left[i] < 0 )
			{
				_left[i] += effect.Interval;
				_frames[i] = (_frames[i] + 1) % effect.Count;
			}
		}
	}

	internal void Restart( int effect )
	{
		_frames[effect] = 0;
		_left[effect] = _mount.Pig.Effect( effect ).Interval;
	}
	internal int Bitmap( int texture )
	{
		if ( !_effects.TryGetValue( texture, out int i ) ) return _mount.Pig.MapBitmap( texture );
		if ( Critical && _mount.Pig.CriticalEffect( i ) is int critical && critical >= 0 ) i = critical;
		return _mount.Pig.EffectBitmap( i, _frames[i] );
	}

	// A blended surface must never write into either cached source. Index 255
	// reveals the base, while 254 punches a hole only on super-transparent layers.
	internal static byte[] Merge( byte[] bottom, byte[] top, int orientation, bool special )
	{
		var pixels = new byte[64 * 64];
		for ( int i = 0; i < pixels.Length; i++ )
		{
			byte c = top[RetailMine.OverlayPixel( i, orientation )];
			pixels[i] = c == 255 ? bottom[i] : special && c == 254 ? (byte)255 : c;
		}
		return pixels;
	}

	internal Material Resolve( int texture, int overlay )
	{
		int bottom = Bitmap( texture ), top = overlay == 0 ? -1 : Bitmap( overlay & 16383 ), orientation = overlay >> 14;
		var key = (bottom, top, orientation);
		if ( _materials.TryGetValue( key, out var result ) ) return result;
		var pig = _mount.Pig;
		bool special = top >= 0 && (pig.Bitmaps[top].Flags & 2) != 0;
		var pixels = Texels( bottom );
		if ( top >= 0 )
			pixels = Merge( pixels, Texels( top ), orientation, special );
		string name = $"descent_mine_{bottom}_{top}_{orientation}";
		var map = Texture.Create( 64, 64, ImageFormat.I8 ).WithName( name ).WithData( pixels ).Finish();
		result = Material.Create( name, "shaders/descent_mine.shader" );
		result.Set( "g_tIndices", map );
		result.Set( "g_tFade", _mount.MineFade() );
		result.Set( "g_tDynamic", _dynamic ?? Texture.Black );
		result.Set( "g_tFaces", _faces ?? Texture.Black );
		result.Set( "g_flUnitScale", PolyModelLoader.UnitScale );
		result.Set( "g_flFlash", _flash / 65536f );
		result.Set( "g_flWhite", _white );
		int flags = special ? 1 : pig.Bitmaps[bottom].Flags;
		result.Set( "g_flCutout", (flags & 1) != 0 ? 1f : 0f );
		result.Set( "g_flUnlit", (flags & 4) != 0 ? 1f : 0f );
		return _materials[key] = result;
	}
}

internal sealed class MineSurface
{
	struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.TexCoord] public Vector4 Uvl;
		[VertexLayout.TexCoord( 1 )] public float Triangle;
	}
	readonly List<Vertex> _vertices = [];
	readonly List<int> _indices = [];
	internal readonly List<Vector3> Positions = [];
	internal void Add( RetailMine mine, int segment, int side, Vector3 origin = default )
	{
		var s = mine.GetSide( segment, side );
		int start = s.Planes.Shape == RetailMine.Shape.Split13 ? 3 : 0;
		for ( int i = 0; i < 6; i++ )
		{
			int j = (start + (i < 3 ? i : i - 1)) % 4;
			var p = mine.Points.Span[mine.Corner( segment, side, j )].Position - origin;
			var uv = s.Corners.Span[j];
			var n = (i < 3 ? s.Planes.First : s.Planes.Second).Direction;
			// Reflecting the mine basis changes handedness. Reverse each triangle
			// for both the renderer and collider, retaining all corner UVLs.
			_indices.Add( _vertices.Count + (i % 3 == 1 ? 1 : i % 3 == 2 ? -1 : 0) );
			Positions.Add( p );
			_vertices.Add( new()
			{
				Position = p,
				Normal = n,
				Triangle = segment * 12 + side * 2 + i / 3,
				Uvl = new Vector4( uv.U, uv.V, uv.Light, mine.Corner( segment, side, j ) )
			} );
		}
	}

	internal void Append( ModelBuilder builder, Material material, bool solid )
	{
		if ( material != null )
		{
			var bounds = new BBox( Positions[0], Positions[0] );
			foreach ( var p in Positions ) bounds = bounds.AddPoint( p );
			var mesh = new Mesh( material );
			mesh.CreateVertexBuffer( _vertices.Count, _vertices.ToArray() );
			mesh.CreateIndexBuffer( _indices.Count, _indices.ToArray() );
			mesh.Bounds = bounds;
			builder.AddMesh( mesh );
		}
		if ( solid ) builder.AddCollisionMesh( Positions, _indices );
	}
}
