using System;
using System.Linq;

namespace Mgs2Tanker.Formats;

using System.Numerics; // inside the namespace so it beats s&box's global Vector3

/// <summary>Loads a .cmdl and binds its submesh textures from the paired .kms.</summary>
public static class ModelLoader
{
	/// <param name="cmdlRelativePath">e.g. "assets/kms/us/_win/a_w12.cmdl"; the .kms sits one folder up.</param>
	public static CmdlMesh Load( IFileSource fs, string cmdlRelativePath, TextureCatalog catalog, Action<string>? warn = null )
	{
		var mesh = CmdlReader.Read( fs.ReadAllBytes( cmdlRelativePath ) );
		var kms = KmsPathFor( cmdlRelativePath );
		if ( !fs.FileExists( kms ) ) { warn?.Invoke( $"{cmdlRelativePath}: no .kms, untextured" ); return mesh; }
		KmsEntry[] entries; KmsBone[] bones; KmsEntry[]? aligned;
		try
		{
			var data = fs.ReadAllBytes( kms );
			aligned = ResolveGroups( mesh, data, out entries, out bool extras );
			bones = KmsReader.ReadBones( data, extras );
		}
		catch ( Exception e ) { warn?.Invoke( $"{kms}: {e.Message}; model untextured" ); return mesh; }
		if ( aligned is null ) { warn?.Invoke( $"{cmdlRelativePath}: {entries.Length} texture slots don't line up with {mesh.Submeshes.Length} groups; untextured" ); return mesh; }
		// Vertices sit relative to their bone; put each group where its bone chain puts it (the model's rest pose).
		if ( bones.Any( b => b.Offset != Vector3.Zero ) ) mesh = Pose( mesh, aligned.Select( e => e.Object ).ToArray(), bones );
		return Bind( mesh, aligned.Select( e => e.Hash ).ToArray(), catalog );
	}

	/// <summary>Each group's bone (from the .kms), or null when the model has none or they don't line up.</summary>
	public static int[]? GroupBones( IFileSource fs, string cmdlRelativePath )
	{
		var kms = KmsPathFor( cmdlRelativePath );
		if ( !fs.FileExists( kms ) ) return null;
		var mesh = CmdlReader.Read( fs.ReadAllBytes( cmdlRelativePath ) );
		return ResolveGroups( mesh, fs.ReadAllBytes( kms ), out _, out _ )?.Select( e => e.Object ).ToArray();
	}

	static KmsEntry[]? ResolveGroups( CmdlMesh mesh, byte[] data, out KmsEntry[] entries, out bool extras )
	{
		entries = KmsReader.ReadEntries( data );
		var primary = AlignEntries( mesh, entries );
		extras = false;
		// Preserve the mesh-less helper quads matched by vertex count (w00b_slt0).
		if ( primary is not null && primary.All( e => e.Object >= 0 ) ) return primary;
		var extended = KmsReader.ReadEntries( data, true );
		if ( extended.Length == entries.Length ) return primary;
		var linked = Linked( mesh.Submeshes, extended, out int missing );
		if ( linked is null || missing != 0 ) return primary;
		extras = true;
		return linked;
	}

	/// <summary>The model's stage origin from its .kms (<see cref="KmsReader.ReadOrigin"/>); zero when there is none.</summary>
	public static Vector3 Origin( IFileSource fs, string cmdlRelativePath, Action<string>? warn = null )
	{
		var kms = KmsPathFor( cmdlRelativePath );
		if ( !fs.FileExists( kms ) ) return default;
		try { return KmsReader.ReadOrigin( fs.ReadAllBytes( kms ) ); }
		catch ( Exception e ) { warn?.Invoke( $"{kms}: {e.Message}; origin taken as zero" ); return default; }
	}

	/// <summary>"assets/kms/us/_win/x.cmdl" → "assets/kms/us/x.kms".</summary>
	public static string KmsPathFor( string cmdlRelativePath )
	{
		var p = cmdlRelativePath.Replace( '\\', '/' );
		int file = p.LastIndexOf( '/' );
		int dir = file > 0 ? p.LastIndexOf( '/', file - 1 ) : -1;
		var stem = p[(file + 1)..];
		if ( stem.EndsWith( ".cmdl", StringComparison.OrdinalIgnoreCase ) ) stem = stem[..^5];
		return (dir >= 0 ? p[..(dir + 1)] : "") + stem + ".kms";
	}

	/// <summary>
	/// One texture hash per .cmdl group, or null when the .kms can't be lined up with the groups. Meshes match groups
	/// in order, each mesh's vertex count at least its group's. Mesh-less objects usually have no group (151 models);
	/// in a few they have a hidden 4-vertex quad each (<see cref="KmsReader.EmptyObject"/> in the result). The
	/// first reading that fits is used.
	/// </summary>
	public static uint[]? Align( int[] groupVertices, KmsEntry[] entries ) => AlignEntries( groupVertices, entries )?.Select( e => e.Hash ).ToArray();

	/// <summary>
	/// The .kms entry (texture and bone) for each .cmdl group. Each group records its object and which of that object's
	/// meshes it is (<see cref="CmdlSubmesh.Object"/>, <see cref="CmdlSubmesh.Mesh"/>); when every link finds its entry,
	/// those are used. Otherwise the groups are lined up by vertex counts (<see cref="Align"/>), and when that fails too,
	/// the groups whose links do find an entry get it and the rest go untextured (org_sgl has groups on two objects its
	/// .kms lacks). Null only when no group links to anything and the counts don't line up.
	/// </summary>
	public static KmsEntry[]? AlignEntries( CmdlMesh mesh, KmsEntry[] entries )
	{
		var linked = Linked( mesh.Submeshes, entries, out int missing );
		if ( linked is not null && missing == 0 ) return linked;
		if ( AlignEntries( GroupVertexCounts( mesh ), entries ) is { } byCounts ) return byCounts;
		return linked is not null && missing < linked.Length ? linked : null;
	}

	/// <summary>The entry each group links to; a group whose link finds nothing gets an untextured entry on no bone.</summary>
	static KmsEntry[]? Linked( CmdlSubmesh[] groups, KmsEntry[] entries, out int missing )
	{
		missing = 0;
		var result = new KmsEntry[groups.Length];
		for ( int g = 0; g < groups.Length; g++ )
		{
			var (obj, sub) = (groups[g].Object, groups[g].Mesh);
			if ( obj < 0 || sub < 0 ) return null;
			int seen = 0, found = -1;
			for ( int i = 0; i < entries.Length && found < 0; i++ )
				if ( entries[i].Object == obj && seen++ == sub ) found = i;
			if ( found < 0 ) { missing++; result[g] = new KmsEntry( 0, 0, -1 ); }
			else result[g] = entries[found];
		}
		return result;
	}

	/// <summary>The .kms entry (texture and bone) for each .cmdl group, lined up by vertex counts as <see cref="Align"/> does.</summary>
	public static KmsEntry[]? AlignEntries( int[] groupVertices, KmsEntry[] entries )
	{
		var meshes = entries.Where( e => !e.IsEmpty ).ToArray();
		if ( Fits( groupVertices, meshes ) ) return meshes;
		if ( Fits( groupVertices, entries ) ) return entries;
		return null;
	}

	/// <summary>
	/// A copy with each group's vertices moved by its bone's offset plus all its ancestors' (<paramref name="groupBones"/>
	/// gives each group's bone). Bones carry no rotation, so this is the rest pose. Bounds are recomputed.
	/// </summary>
	public static CmdlMesh Pose( CmdlMesh mesh, int[] groupBones, KmsBone[] bones )
	{
		var world = new Vector3[bones.Length];
		for ( int b = 0; b < bones.Length; b++ )
		{
			var at = Vector3.Zero;
			for ( int k = b, guard = 0; k >= 0 && guard <= bones.Length; k = bones[k].Parent, guard++ ) at += bones[k].Offset;
			world[b] = at;
		}
		var pos = mesh.Positions.ToArray();
		var moved = new bool[pos.Length];
		for ( int g = 0; g < mesh.Submeshes.Length && g < groupBones.Length; g++ )
		{
			int bone = groupBones[g];
			if ( bone < 0 || bone >= bones.Length ) continue;
			var s = mesh.Submeshes[g];
			for ( int i = s.IndexStart; i < s.IndexStart + s.IndexCount && i < mesh.Indices.Length; i++ )
			{
				int v = mesh.Indices[i];
				if ( moved[v] ) continue;
				moved[v] = true;
				pos[v] += world[bone];
			}
		}
		Vector3 min = new( float.MaxValue ), max = new( float.MinValue );
		foreach ( var v in mesh.Indices ) { min = Vector3.Min( min, pos[v] ); max = Vector3.Max( max, pos[v] ); }
		if ( mesh.Indices.Length == 0 ) { min = mesh.BoundsMin; max = mesh.BoundsMax; }
		return mesh with { Positions = pos, BoundsMin = min, BoundsMax = max };
	}

	static bool Fits( int[] groupVertices, KmsEntry[] entries )
	{
		if ( entries.Length != groupVertices.Length ) return false;
		for ( int i = 0; i < entries.Length; i++ )
			if ( entries[i].IsEmpty ? groupVertices[i] != 4 : entries[i].Vertices < groupVertices[i] ) return false;
		return true;
	}

	/// <summary>Distinct vertices each group's triangles use.</summary>
	public static int[] GroupVertexCounts( CmdlMesh mesh ) =>
		mesh.Submeshes.Select( s => mesh.Indices.Skip( s.IndexStart ).Take( s.IndexCount ).Distinct().Count() ).ToArray();

	/// <summary>Counts must match exactly; otherwise every submesh stays untextured (fallback material).</summary>
	public static CmdlMesh Bind( CmdlMesh mesh, uint[] hashes, TextureCatalog catalog )
	{
		if ( hashes.Length != mesh.Submeshes.Length ) return mesh;
		var subs = mesh.Submeshes.Select( ( s, i ) => hashes[i] == KmsReader.EmptyObject
			? s with { TextureName = null, Hidden = true }
			: s with { TextureName = hashes[i] == 0 ? null : catalog.NameFor( hashes[i] ) } ).ToArray();
		return mesh with { Submeshes = subs };
	}
}
