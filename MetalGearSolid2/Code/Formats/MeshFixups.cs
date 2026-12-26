using System;
using System.Linq;

namespace Mgs2Tanker.Formats;

using System.Numerics; // inside the namespace so it beats s&box's global Vector3

/// <summary>Engine-independent helpers used by the s&amp;box loaders (kept here so they're unit-tested).</summary>
public static class MeshFixups
{
	public static bool BridgePane( string? name ) =>
		name is "w01e_window01_alp.bmp.ctxr" or "w01e_window02_alp.bmp.ctxr";

	// The bright bridge lights otherwise wash out the night exterior.
	// Preserve the streaks and variations in the original glass texture.
	public static byte[] TintPane( byte[] rgba )
	{
		for ( int i = 3; i < rgba.Length; i += 4 ) rgba[i] /= 6;
		return rgba;
	}

	public const string NotDetected = "MGS2 not detected";

	/// <summary>True when <paramref name="root"/> looks like an MGS2 MC install with Tanker data.</summary>
	public static bool DetectAt( IFileSource? fs ) =>
		fs is not null && fs.DirectoryExists( FileIndex.ModelDir ) && fs.DirectoryExists( FileIndex.LevelDir );

	/// <summary>Stage geometry pieces (stem = stage id + suffix, e.g. "w00a1") and big meshes get mesh collision; small props a convex hull.</summary>
	public static bool UseMeshCollision( string stem, int vertexCount ) =>
		vertexCount > 2000 || (stem.Length >= 4 && TankerStages.IsTanker( stem[..4] ));

	/// <summary>What collides: visible groups, minus those whose texture <paramref name="seeThrough"/> says is alpha-blended (fog, shadow and glow overlays).</summary>
	public static int[] CollisionIndices( int[] indices, CmdlSubmesh[] submeshes, Func<string, bool> seeThrough ) =>
		VisibleIndices( indices, submeshes.Where( s => s.TextureName is null || !seeThrough( s.TextureName ) ).ToArray() );

	/// <summary>The indices of every group that is not <see cref="CmdlSubmesh.Hidden"/>, in order.</summary>
	public static int[] VisibleIndices( int[] indices, CmdlSubmesh[] submeshes )
	{
		var o = new System.Collections.Generic.List<int>( indices.Length );
		foreach ( var s in submeshes )
			if ( !s.Hidden )
				for ( int i = s.IndexStart; i < s.IndexStart + s.IndexCount && i < indices.Length; i++ ) o.Add( indices[i] );
		return o.ToArray();
	}

	/// <summary>
	/// How an RGBA8888 image (alpha already doubled by <see cref="BgraToRgba"/>) should be drawn. Opaque when no pixel
	/// is under half alpha. Otherwise translucent when over 10% of pixels are in-between (alpha 17-239): the soft
	/// <c>_alp</c> shadows, fog and glows. Otherwise cut out: the hard-edged <c>_msk</c> railings and grates, where
	/// even one clear pixel counts. With the texture's name, an <c>_alp</c> texture that is opaque but not fully, or
	/// translucent but averaging at least 160 alpha, is <see cref="AlphaMode.Glazed"/>: a floor drawn see-through.
	/// </summary>
	public static AlphaMode ClassifyAlpha( byte[] rgba, string? textureName )
	{
		if ( BridgePane( textureName ) ) return AlphaMode.Glazed;
		var mode = ClassifyAlpha( rgba );
		if ( !HasPart( textureName, "alp" ) ) return mode;
		// The holds use translucent slotted panels as the only surface over
		// the service ducts. They average 110 alpha, like a soft decal.
		if ( mode == AlphaMode.Translucent && string.Equals( textureName, "w04a_floor_slit_alp.bmp.ctxr", StringComparison.OrdinalIgnoreCase ) )
			return AlphaMode.Glazed;
		if ( mode == AlphaMode.Opaque )
		{
			for ( int i = 3; i < rgba.Length; i += 4 ) if ( rgba[i] < 255 ) return AlphaMode.Glazed;
			return mode;
		}
		if ( mode == AlphaMode.Translucent )
		{
			// Mostly solid on average (wet floors average 190-230; shadow and fog decals 110 at most): a floor, so it
			// keeps its collision. w01a's fl02a was a hole in the floor as a decal.
			long sum = 0; int n = rgba.Length / 4;
			for ( int i = 3; i < rgba.Length; i += 4 ) sum += rgba[i];
			if ( n > 0 && sum >= 160L * n ) return AlphaMode.Glazed;
		}
		return mode;
	}

	static bool HasPart( string? textureName, string part )
	{
		if ( string.IsNullOrEmpty( textureName ) ) return false;
		int dot = textureName.IndexOf( '.' );
		return ( dot >= 0 ? textureName[..dot] : textureName ).ToLowerInvariant().Split( '_' ).Contains( part );
	}

	public static AlphaMode ClassifyAlpha( byte[] rgba )
	{
		int below = 0, soft = 0, n = rgba.Length / 4;
		for ( int i = 3; i < rgba.Length; i += 4 )
		{
			byte a = rgba[i];
			if ( a < 128 ) below++;
			if ( a > 16 && a < 240 ) soft++;
		}
		if ( below == 0 ) return AlphaMode.Opaque;
		return soft * 10 > n ? AlphaMode.Translucent : AlphaMode.Cutout;
	}

	/// <summary>BGRA with PS2-style alpha (0x80 = opaque) → RGBA8888.</summary>
	public static byte[] BgraToRgba( byte[] bgra )
	{
		if ( bgra.Length % 4 != 0 ) throw new ArgumentException( "length must be a multiple of 4", nameof( bgra ) );
		var o = new byte[bgra.Length];
		for ( int i = 0; i < bgra.Length; i += 4 )
		{
			o[i] = bgra[i + 2];
			o[i + 1] = bgra[i + 1];
			o[i + 2] = bgra[i];
			o[i + 3] = (byte)Math.Min( 255, bgra[i + 3] * 2 );
		}
		return o;
	}

	/// <summary>
	/// MGS2 marks blending in texture names: an "add" part (glows, light shafts, window fog) adds its colour, scaled by
	/// alpha; a "sub" part (floor shadows) subtracts it. Only whole parts between underscores count.
	/// </summary>
	public static BlendKind BlendFor( string? textureName )
	{
		if ( string.IsNullOrEmpty( textureName ) ) return BlendKind.Normal;
		int dot = textureName.IndexOf( '.' );
		var parts = ( dot >= 0 ? textureName[..dot] : textureName ).ToLowerInvariant().Split( '_' );
		if ( parts.Contains( "sub" ) ) return BlendKind.Subtract;
		if ( parts.Contains( "add" ) ) return BlendKind.Additive;
		return BlendKind.Normal;
	}

	/// <summary>
	/// Turns a subtractive texture (RGBA8888) into one for a multiply blend: each channel becomes 1 − colour × alpha,
	/// opaque. Subtracting c·a from the scene and multiplying it by (1 − c·a) darken alike where the scene is bright,
	/// and multiplying never goes below black. Returns a copy.
	/// </summary>
	public static byte[] SubtractToMultiply( byte[] rgba )
	{
		var o = new byte[rgba.Length];
		for ( int i = 0; i + 3 < rgba.Length; i += 4 )
		{
			int a = rgba[i + 3];
			for ( int c = 0; c < 3; c++ ) o[i + c] = (byte)( 255 - ( rgba[i + c] * a + 127 ) / 255 );
			o[i + 3] = 255;
		}
		return o;
	}

	/// <summary>
	/// Whether a group is a flat card: its thinnest extent is under a tenth of its widest. The holds' lamp glows are
	/// closed domes about 2 m across instead; drawn from both sides, the near and far layers add up into a blob.
	/// </summary>
	public static bool IsCard( Vector3[] positions, int[] indices, CmdlSubmesh s )
	{
		var min = new Vector3( float.MaxValue ); var max = new Vector3( float.MinValue );
		for ( int i = s.IndexStart; i < s.IndexStart + s.IndexCount && i < indices.Length; i++ )
		{
			var p = positions[indices[i]];
			min = Vector3.Min( min, p ); max = Vector3.Max( max, p );
		}
		if ( min.X > max.X ) return true;
		var e = max - min;
		float widest = MathF.Max( e.X, MathF.Max( e.Y, e.Z ) ), thinnest = MathF.Min( e.X, MathF.Min( e.Y, e.Z ) );
		return thinnest < widest * 0.1f;
	}

	/// <summary>
	/// Draws the chosen groups from both sides, as MGS2 does for its overlay cards: their triangles are appended again,
	/// reversed, as one more group per chosen group. Other groups are untouched.
	/// </summary>
	public static (int[] Indices, CmdlSubmesh[] Submeshes) DoubleSided( int[] indices, CmdlSubmesh[] submeshes, Func<CmdlSubmesh, bool> pick )
	{
		var idx = new System.Collections.Generic.List<int>( indices );
		var subs = new System.Collections.Generic.List<CmdlSubmesh>( submeshes );
		foreach ( var s in submeshes )
		{
			if ( s.Hidden || s.TextureName is null || !pick( s ) ) continue;
			int start = idx.Count;
			for ( int t = s.IndexStart; t + 2 < s.IndexStart + s.IndexCount && t + 2 < indices.Length; t += 3 )
				idx.AddRange( new[] { indices[t], indices[t + 2], indices[t + 1] } );
			subs.Add( new CmdlSubmesh( start, idx.Count - start, s.TextureName ) );
		}
		return (idx.ToArray(), subs.ToArray());
	}

	/// <summary>
	/// Index order to hand s&amp;box: each triangle reversed. MGS2 stores faces turned away from the visible side
	/// (a hold floor's stored face and normals point down, see docs/formats/cmdl.md). Returns a copy.
	/// </summary>
	public static int[] RenderIndices( int[] indices )
	{
		var o = new int[indices.Length];
		for ( int i = 0; i < o.Length; i++ ) o[i] = indices[i];
		for ( int t = 0; t + 2 < o.Length; t += 3 ) (o[t + 1], o[t + 2]) = (o[t + 2], o[t + 1]);
		return o;
	}

	/// <summary>Replaces stored zero normals with the average of adjacent face normals.</summary>
	public static Vector3[] RecomputeMissingNormals( CmdlMesh m )
	{
		var result = new Vector3[m.Normals.Length];
		for ( int i = 0; i < result.Length; i++ ) result[i] = m.Normals[i]; // Array.Clone is not on the s&box whitelist
		if ( !result.Any( v => v == Vector3.Zero ) ) return result;
		var acc = new Vector3[result.Length];
		for ( int t = 0; t + 2 < m.Indices.Length; t += 3 )
		{
			int a = m.Indices[t], b = m.Indices[t + 1], c = m.Indices[t + 2];
			var f = Vector3.Cross( m.Positions[b] - m.Positions[a], m.Positions[c] - m.Positions[a] );
			acc[a] += f; acc[b] += f; acc[c] += f;
		}
		for ( int i = 0; i < result.Length; i++ )
			if ( result[i] == Vector3.Zero && acc[i] != Vector3.Zero )
				result[i] = Vector3.Normalize( acc[i] );
		return result;
	}
}

/// <summary>How a texture combines with what is behind it, from its name: see <see cref="MeshFixups.BlendFor"/>.</summary>
public enum BlendKind { Normal, Additive, Subtract }

/// <summary>How a texture's alpha is drawn: see <see cref="MeshFixups.ClassifyAlpha"/>.</summary>
/// <summary>
/// How a texture's alpha is drawn. <see cref="Glazed"/>: a solid surface drawn see-through, the wet decks and polished
/// floors (<c>_alp</c>, mostly but not fully opaque) laid over the game's mirrored reflection copies.
/// </summary>
public enum AlphaMode { Opaque, Cutout, Translucent, Glazed }
