namespace UnrealEngine5;

public abstract partial class GameMount
{
	void RegisterPackages( MountContext context, PakDirectory directory, AssetRegistry registry )
	{
		if ( directory.Files.TryGetValue( Project + "/Config/DefaultEngine.ini", out int config ) )
			surfaceTypes = new( () => PhysicalMaterialData.ReadSurfaceTypes( Pak.Read( config ) ) );

		var sounds = new Wwise.SoundIndex( registry );
		var blends = new List<(int Skeleton, string Name, Package Package)>();
		int skeletonKey = registry.Key( "Skeleton" );
		int srgbKey = registry.Key( "SRGB" );
		int additiveKey = registry.Key( "AdditiveAnimType" );

		foreach ( var (path, type, asset, tags) in registry.Read() )
		{
			// Only look up files for classes we mount. Wwise uses its own bank index.
			Package? Resolve()
			{
				var file = path.StartsWith( "/Game/", StringComparison.Ordinal ) ? path : SharedPackage( path, type );
				return file is not null && directory.TryFind( file, out var package ) ? package : null;
			}

			switch ( type )
			{
				case "StaticMesh" or "SkeletalMesh" when Resolve() is { } mesh:
					var name = RelativePath( path );
					bool skeletal = type == "SkeletalMesh";
					int rig = skeletal ? registry.Tag( tags, skeletonKey ) : -1;
					context.Add( ResourceType.Model, $"models/{name[..(name.LastIndexOf( '/' ) + 1)]}{asset}", new ModelLoader( mesh, skeletal, asset, rig ) );
					break;

				case "PhysicalMaterial" when Resolve() is { } surface:
					context.Add( ResourceType.GameResource, $"surfaces/{RelativePath( path )}.surface", new SurfaceLoader( surface ) );
					break;

				case "PhysicsAsset" when Resolve() is { } physics:
					dependencies[path] = physics;
					break;

				case "Material" or "MaterialInstanceConstant" when Resolve() is { } material:
					dependencies[path] = material;
					context.Add( ResourceType.Material, $"materials/{RelativePath( path )}", new MaterialLoader( path ) );
					break;

				case "Texture2D" when Resolve() is { } texture:
					if ( registry.Text( tags, srgbKey ) == "False" ) linearTextures.Add( path );
					context.Add( ResourceType.Texture, $"textures/{RelativePath( path )}", new TextureLoader( texture ) );
					break;

				case "Skeleton" when Resolve() is { } skeleton:
					dependencies[path] = skeleton;
					context.Add( ResourceType.AnimationSkeleton, $"skeletons/{RelativePath( path )}", new SkeletonLoader( path ) );
					break;

				case "AnimSequence" when Resolve() is { } clip:
					dependencies[path] = clip;
					if ( registry.Text( tags, additiveKey ) == "AAT_RotationOffsetMeshSpace" ) meshSpace.Add( path );
					IndexClip( registry.Tag( tags, skeletonKey ), asset, path );
					context.Add( ResourceType.AnimationClip, $"animations/{RelativePath( path )}", new AnimationLoader( path ) );
					break;

				case "AnimMontage" when Resolve() is { } montage:
					context.Add( ResourceType.AnimationGraph, $"animations/{RelativePath( path )}", new MontageLoader( montage ) );
					break;

				case "BlendSpace" or "BlendSpace1D" or "AimOffsetBlendSpace" when Resolve() is { } blend:
					blends.Add( (registry.Tag( tags, skeletonKey ), path, blend) );
					break;

				case "AkAudioEvent":
					sounds.AddEvent( path, tags );
					break;

				case "AkSwitchValue":
					sounds.AddSwitch( path, tags );
					break;
			}
		}

		// A blend space can precede its sequences. Skip rigs with no shipped clips.
		foreach ( var blend in blends )
			if ( blend.Skeleton < 0 || clips.ContainsKey( blend.Skeleton ) )
				context.Add( ResourceType.AnimationGraph, $"animations/{RelativePath( blend.Name )}", new BlendSpaceLoader( blend.Package ) );

		foreach ( var (name, media) in sounds.Read( Pak, directory.Files ) )
			context.Add( ResourceType.Sound, $"sounds/{name}", new SoundLoader( media ) );
	}
}
