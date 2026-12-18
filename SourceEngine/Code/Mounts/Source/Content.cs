using System;

namespace Source1;

public abstract partial class SourceGameMount
{
	internal Material LoadContentMaterial( string path, string contentRoot = "" )
	{
		path = NormalizeMaterialPath( path );
		return Material.Load( GetRegisteredContentPath( path, ResourceType.Material, ".vmat", contentRoot ) );
	}

	internal SoundFile LoadContentSound( string path, string contentRoot = "", int? channel = null )
	{
		var resource = GetRegisteredContentPath( path, ResourceType.Sound, ".vsnd", contentRoot );
		if ( channel is null ) return SoundFile.Load( resource );
		var file = FindContentFile( index, path, contentRoot ) ?? path;
		var name = $"{resource}.channel{channel}.vsnd";
		return SourceSoundLoader.LoadSound( name, this, file, channel );
	}

	internal string GetBreakModelPath( string path )
	{
		var resource = GetContentPath( path );
		if ( resource is null ) return null;
		return GetByPath( $"{resource}.vmdl" ) is { Type: ResourceType.Model } loader ? loader.Path : null;
	}

	private string GetRegisteredContentPath( string path, ResourceType type, string extension, string contentRoot )
	{
		path = path.Replace( '\\', '/' );
		path = FindContentFile( index, path, contentRoot ) ?? path;
		var resource = $"mount://{Ident}/{path}{extension}";
		if ( GetByPath( resource ) is not { } loader || loader.Type != type )
			throw new FileNotFoundException( $"Resource '{resource}' is not registered in mounted content.", path );
		return loader.Path;
	}

	internal virtual Material CreateProceduralSky( VmtFile face, string name, string contentRoot ) => null;
	internal virtual Component CreateMapPoint( MapEntity entity, GameObject world, BspFile bsp, string contentRoot ) => null;

	internal virtual string ResolveShader( string shader ) => shader;

	internal SourceMaterial GetSourceMaterial( string path )
	{
		using var files = AcquireIndex();
		path = NormalizeMaterialPath( files, path );
		Lazy<SourceMaterial> source;
		lock ( indexLock )
		{
			var filename = ResolveContentFile( files, path );
			var map = activeContentMap;
			var cacheKey = MapCacheKey( files, map ) + filename;
			if ( !files.MaterialSources.TryGetValue( cacheKey, out source ) )
				files.MaterialSources.Add( cacheKey, source = new Lazy<SourceMaterial>( () =>
					SourceMaterial.Read( this, path, files.Scope, ( file, root ) => OpenContentFile( files, map, file, root ) ) ) );
		}
		return source.Value;
	}

	internal SourceModel ReadSourceModel( string path, string contentRoot = "", bool readLighting = false, bool animated = false )
	{
		using var files = AcquireIndex();
		return ReadSourceModel( files, path, contentRoot, readLighting, animated );
	}

	internal async Task<SourceModel> PrepareSourceModel( string path )
	{
		using var files = AcquireIndex();
		await GameTask.WorkerThread();
		return ReadSourceModel( files, path, "", false, true );
	}

	private SourceModel ReadSourceModel( FileIndex files, string path, string contentRoot, bool readLighting, bool animated )
	{
		var filename = ResolveContentFile( files, path, contentRoot );
		var root = GetContentRoot( filename, "models" );
		var map = activeContentMap;
		// Maps can ship different animation includes under the same model path.
		var cache = animated ? files.AnimationFiles.GetOrAdd( MapCacheKey( files, map ) + root, _ => new( StringComparer.OrdinalIgnoreCase ) ) : null;
		Stream OpenOptional( string file ) => FindContentFile( files, file, root ) is { } found && TryFindContentSource( files, map, found, out var source ) ? source.Open() : null;
		return SourceModel.Read( this, filename, readLighting,
			file => OpenContentFile( files, map, file, root ), OpenOptional, cache );
	}

	internal SourceTexture GetSourceTexture( string path, string contentRoot = "" )
	{
		path = path.Replace( '\\', '/' );
		using var files = AcquireIndex();
		Lazy<SourceTexture> source;
		lock ( indexLock )
		{
			if ( !files.Files.ContainsKey( path ) )
				path = VmtFile.NormalizePath( path, ".vtf" );
			var filename = ResolveContentFile( files, path, contentRoot );
			var map = activeContentMap;
			var cacheKey = MapCacheKey( files, map ) + filename;
			if ( !files.TextureSources.TryGetValue( cacheKey, out source ) )
			{
				if ( !TryFindContentSource( files, map, filename, out var file ) )
					throw new FileNotFoundException( $"Texture '{filename}' was not found in mounted content.", filename );
				files.TextureSources.Add( cacheKey, source = new Lazy<SourceTexture>( () =>
					SourceTexture.Read( file, $"mount://{Ident}/{filename}.vtex" ) ) );
			}
		}
		return source.Value;
	}

	internal static string GetContentRoot( string path, string folder )
	{
		path = path.Replace( '\\', '/' );
		if ( path.StartsWith( $"{folder}/", StringComparison.OrdinalIgnoreCase ) )
			return "";
		var start = path.IndexOf( $"/{folder}/", StringComparison.OrdinalIgnoreCase );
		return start < 0 ? "" : path[..(start + 1)];
	}

	private string NormalizeMaterialPath( string path ) => NormalizeMaterialPath( index, path );

	private static string NormalizeMaterialPath( FileIndex files, string path )
	{
		path = path.Replace( '\\', '/' );
		return files.Files.ContainsKey( path ) ? path : VmtFile.NormalizePath( path, ".vmt" );
	}

	private static string FindContentFile( FileIndex files, string path, string contentRoot = "" )
	{
		path = path.Replace( '\\', '/' );
		while ( contentRoot is { Length: > 0 } )
		{
			if ( files.Files.ContainsKey( $"{contentRoot}{path}" ) )
				return $"{contentRoot}{path}";
			contentRoot = files.ContentParents.GetValueOrDefault( contentRoot, "" );
		}
		return files.Files.ContainsKey( path ) ? path : null;
	}

	private static string ResolveContentFile( FileIndex files, string path, string contentRoot = "" )
	{
		if ( FindContentFile( files, path, contentRoot ) is { } filename )
			return filename;
		throw new FileNotFoundException( $"File '{path}' was not found in mounted content.", path );
	}

	internal void TrackMaterialSource( Material material, SourceMaterial source )
	{
		lock ( indexLock )
		{
			if ( !ReferenceEquals( source.Scope, index.Scope ) )
				throw new ObjectDisposedException( nameof( SourceMaterial ), "The material import snapshot was retired." );
			index.MaterialVariants.AddOrUpdate( material, new SourceMaterialVariant( source ) );
		}
	}

	internal Vector2 GetMaterialMappingSize( Material material, BspTexData data )
	{
		SourceMaterial source;
		lock ( indexLock )
			source = material is not null && index.MaterialVariants.TryGetValue( material, out var variant ) ? variant.Source : null;
		return source is not null && source.TryGetMappingSize( out var size )
			? size : new Vector2( Math.Max( data.Width, 1 ), Math.Max( data.Height, 1 ) );
	}

	internal SourceMaterial GetMaterialSource( Material material )
	{
		lock ( indexLock )
			return material is not null && index.MaterialVariants.TryGetValue( material, out var variant ) ? variant.Source : null;
	}

	internal Material CreateMaterialVariant( Material original, string name, SourceMaterialOverrides bindings = null )
	{
		SourceMaterialVariant source;
		lock ( indexLock )
		{
			if ( original is null )
				throw new InvalidOperationException( "A missing material cannot be used to build a skin variant." );
			if ( !index.MaterialVariants.TryGetValue( original, out source ) )
				source = SourceMaterialVariant.ReadEngineFallback( original, index.Scope )
					?? throw new InvalidOperationException( $"Material '{original.Name}' has no import provenance; a skin variant cannot be built." );
		}
		if ( bindings is not null )
			source = source.WithOverrides( bindings );
		var material = source.Create( name );
		lock ( indexLock )
		{
			if ( !ReferenceEquals( source.Scope, index.Scope ) )
				throw new ObjectDisposedException( nameof( SourceMaterial ), "The material import snapshot was retired." );
			index.MaterialVariants.AddOrUpdate( material, source );
		}
		return material;
	}
}
