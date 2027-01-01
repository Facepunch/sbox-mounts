using Sandbox.Animation;

namespace UnrealEngine5;

public abstract partial class GameMount
{
	// Unreal-only data needed during conversion. s&box owns the resulting resources.
	readonly Dictionary<string, Package> dependencies = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, MaterialData> materials = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, SkeletonData> skeletons = new( StringComparer.OrdinalIgnoreCase );
	readonly HashSet<string> linearTextures = new( StringComparer.OrdinalIgnoreCase );
	readonly HashSet<string> meshSpace = new( StringComparer.OrdinalIgnoreCase );
	Dictionary<int, Dictionary<string, string>> clips = new();

	Lazy<Dictionary<byte, string>> surfaceTypes;

	internal string SurfaceType( byte type ) => surfaceTypes?.Value.GetValueOrDefault( type );
	internal virtual string SurfaceName( string type ) => type;

	internal Surface LoadSurface( string path )
	{
		var resource = ResourcePath( path ?? "/Engine/EngineMaterials/DefaultPhysicalMaterial", "surfaces", ".surface" );
		return GameResource.Load<Surface>( resource );
	}

	internal string MaterialSurface( string path ) => path is not null && dependencies.ContainsKey( path ) ? ReadMaterial( path ).PhysicalMaterial : null;

	internal string MaterialPath( string path ) => ResourcePath( path, "materials", ".vmat" );
	internal string TexturePath( string path ) => ResourcePath( path, "textures", ".vtex" );
	internal string SkeletonPath( string path ) => ResourcePath( path, "skeletons", ".skel" );
	internal string ClipPath( string path ) => ResourcePath( path, "animations", ".anim" );

	static ReadOnlySpan<char> RelativePath( string path ) =>
		path.AsSpan( path.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) ? 6 : 1 );

	string ResourcePath( string path, string folder, string extension )
	{
		if ( string.IsNullOrEmpty( path ) || path[0] != '/' ) return null;
		return $"mount://{Ident}/{folder}/{RelativePath( path )}{extension}";
	}

	// Model-relative graph paths use the sequence name within the mesh's skeleton.
	void IndexClip( int skeleton, string name, string path )
	{
		if ( skeleton < 0 ) return;
		if ( !clips.TryGetValue( skeleton, out var sequences ) )
			clips[skeleton] = sequences = new( StringComparer.OrdinalIgnoreCase );
		if ( sequences.TryAdd( name, path ) ) return;

		// Ambiguous shortcuts must use their animation folder, regardless of registry order.
		if ( sequences[name] is { } first )
		{
			if ( first.Equals( path, StringComparison.OrdinalIgnoreCase ) ) return;
			sequences[RelativePath( first ).ToString()] = first;
			sequences[name] = null;
		}
		sequences[RelativePath( path ).ToString()] = path;
	}

	internal string ClipForSkeleton( int skeleton, string name ) => clips.GetValueOrDefault( skeleton )?.GetValueOrDefault( name );

	internal bool IsSrgb( string path ) => !linearTextures.Contains( path );

	internal GraphBuilder.LayerBlendMode BlendMode( string path ) => meshSpace.Contains( path )
		? GraphBuilder.LayerBlendMode.ModelSpaceAdditive : GraphBuilder.LayerBlendMode.Additive;

	internal PackageData Dependency( string name ) => name is not null && dependencies.TryGetValue( name, out var asset ) ? new( Pak, asset ) : null;

	internal SkeletonData ReadSkeleton( string name )
	{
		if ( !skeletons.TryGetValue( name, out var rig ) )
			skeletons[name] = rig = new SkeletonData( Dependency( name ) );
		return rig;
	}

	internal MaterialData ReadMaterial( string name, int depth = 0 )
	{
		if ( materials.TryGetValue( name, out var data ) ) return data;
		if ( depth > 32 ) throw new InvalidDataException( "Invalid material parent chain." );
		data = new MaterialData( Dependency( name ) );
		if ( data.Parent is { } parent && dependencies.ContainsKey( parent ) )
			data.Inherit( ReadMaterial( parent, depth + 1 ) );
		return materials[name] = data;
	}

	protected override void Shutdown()
	{
		surfaceTypes = null;
		dependencies.Clear();
		materials.Clear();
		skeletons.Clear();
		linearTextures.Clear();
		clips = new(); // A child lookup may still be reading the previous index.
		meshSpace.Clear();
		Pak?.Dispose();
		Pak = null;
	}
}
