using System.Text;


namespace IdTech3.jedi;

public abstract partial class JediMount
{
	private readonly Dictionary<string, GlaSkeleton> skeletons = new( StringComparer.OrdinalIgnoreCase );
	public string[] GlmPaths
	{
		get
		{
			lock ( gate )
				return FilePaths.Where( p => p.EndsWith( ".glm" ) ).OrderBy( p => p, StringComparer.Ordinal ).ToArray();
		}
	}

	public GlaSkeleton LoadSkeleton( GlmMesh mesh )
	{
		lock ( gate )
		{
			if ( mesh.AnimationPath == "*default" )
				return GlaSkeleton.Default( mesh.BoneCount );
			if ( !skeletons.TryGetValue( mesh.AnimationPath, out var skeleton ) )
			{
				skeleton = GlaSkeleton.Parse( ReadFile( mesh.AnimationPath ) );
				skeleton.SourcePath = mesh.AnimationPath;
				skeletons.Add( mesh.AnimationPath, skeleton );
			}

			if ( skeleton.Bones.Length < mesh.BoneCount )
				throw new System.IO.InvalidDataException( "GLM references more bones than its GLA" );
			return skeleton;
		}
	}

	public GlaSkeleton.Clip[] LoadCharacterClips( GlmMesh mesh, GlaSkeleton skeleton )
	{
		if ( mesh.AnimationPath == "*default" )
			return Array.Empty<GlaSkeleton.Clip>();
		var cfg = ReadFile( System.IO.Path.GetDirectoryName( mesh.AnimationPath ).Replace( '\\', '/' ) + "/animation.cfg" );
		return cfg == null ? Array.Empty<GlaSkeleton.Clip>() : GlaSkeleton.ParseClips( Encoding.UTF8.GetString( cfg ), skeleton.FrameCount );
	}

	public Dictionary<string, string> LoadCharacterSkin( string modelPath, string skinPath = null )
	{
		lock ( gate )
		{
			string directory = System.IO.Path.GetDirectoryName( modelPath ).Replace( '\\', '/' );
			if ( skinPath == null )
			{
				string stem = System.IO.Path.ChangeExtension( modelPath, null );
				skinPath = new[]
				{
					stem + "_default.skin",
					directory + "/model_default.skin",
					stem + ".skin"
				}.FirstOrDefault( p => fileSystem.Exists( p ) );
			}

			if ( skinPath != null )
				return JediSkin.Parse( Encoding.UTF8.GetString( ReadFile( skinPath ) ?? throw new System.IO.FileNotFoundException( skinPath ) ) );
			var result = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			// Customizable Jaden meshes split their default appearance into head, torso and lower skins.
			foreach ( var part in new[]
			{
				"head_",
				"torso_",
				"lower_"
			}

			)
			{
				var path = FilePaths.Where( p => p.StartsWith( directory + "/" + part, StringComparison.Ordinal ) && p.EndsWith( ".skin" ) ).OrderBy( p => p, StringComparer.Ordinal ).FirstOrDefault();
				if ( path != null )
					foreach ( var pair in JediSkin.Parse( Encoding.UTF8.GetString( ReadFile( path ) ) ) )
						result[pair.Key] = pair.Value;
			}

			return result;
		}
	}

	private void RegisterCharacterSkins( MountContext context )
	{
		foreach ( var path in FilePaths.Where( p => p.StartsWith( "models/players/" ) && p.EndsWith( ".skin" ) ).OrderBy( p => p, StringComparer.Ordinal ) )
		{
			var basename = System.IO.Path.GetFileNameWithoutExtension( path );
			if ( !basename.StartsWith( "model_", StringComparison.Ordinal ) )
				continue;
			var source = System.IO.Path.GetDirectoryName( path ).Replace( '\\', '/' ) + "/model.glm";
			if ( fileSystem.Exists( source ) )
				context.Add( ResourceType.Model, path, new GhoulCharacterResource( source, path ) );
		}
	}
}
