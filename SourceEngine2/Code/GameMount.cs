using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace SourceEngine2;

/// <summary>Mount compiled models, materials and textures from a Source 2 game's Steam installation.</summary>
public abstract class GameMount : BaseGameMount
{
	/// <summary>The directory VPK or loose assets folder, relative to the Steam installation directory.</summary>
	protected abstract string ContentPath { get; }

	/// <summary>The Steam application that provides the content.</summary>
	public abstract override long? SteamAppId { get; }

	/// <summary>Choose the engine shader for an authored shader name. Defaults to the authored name.</summary>
	protected virtual string ResolveShader( string shader ) => shader;

	protected virtual string FindDependency( string path ) => GetByPath( $"mount://{Ident}/{path}" )?.Path;

	protected virtual string FindMaterial( string modelPath, string path ) => FindDependency( path );

	protected virtual Material LoadMaterial( string path, byte[] bytes, Func<string, Texture> resolveTexture )
		=> Material.FromVmat( path, bytes, ResolveShader, resolveTexture );

	BaseFileSystem files;
	Archives archives;

	protected override void Initialize( InitializeContext context )
	{
		files = SteamAppId is long appId ? context.GetFileSystem( appId ) : null;
		IsInstalled = files is not null && (files.FileExists( ContentPath ) || files.DirectoryExists( ContentPath ));
	}

	protected override Task Mount( MountContext context )
	{
		if ( files.DirectoryExists( ContentPath ) )
		{
			var assets = files.CreateSubSystem( ContentPath );
			byte[] Read( string path )
			{
				var compiled = path + "_c";
				return assets.FileExists( compiled ) ? assets.ReadAllBytes( compiled ).ToArray() : null;
			}
			Register( context, assets.FindFile( "/", "*_c", recursive: true ), Read );
		}
		else
		{
			MountArchives( context );
		}
		IsMounted = true;
		return Task.CompletedTask;
	}

	void MountArchives( MountContext context )
	{
		archives = new Archives { Primary = OpenArchive( ContentPath ) };
		Register( context, archives.Primary.Files, archives.Read );
		const string corePath = "game/core/pak01_dir.vpk";
		if ( files.FileExists( corePath ) )
		{
			archives.Core = OpenArchive( corePath );
			Register( context, archives.Core.Files, archives.Read, archives.Primary );
		}
	}

	VpkArchive OpenArchive( string path ) => new( path, name => files.OpenRead( name ) );

	void Register( MountContext context, IEnumerable<string> paths, Func<string, byte[]> read, VpkArchive shadowedBy = null )
	{
		foreach ( var path in paths )
		{
			var type = Path.GetExtension( path.AsSpan() ) switch
			{
				".vtex_c" => ResourceType.Texture,
				".vmat_c" => ResourceType.Material,
				".vmdl_c" => ResourceType.Model,
				_ => (ResourceType?)null
			};

			if ( !type.HasValue || path.StartsWith( "panorama/", StringComparison.OrdinalIgnoreCase ) || shadowedBy?.Contains( path ) == true ) continue;
			context.Add( type.Value, path[..^2], new Asset( read ) );
		}
	}

	protected override void Shutdown()
	{
		archives?.Dispose();
		archives = null;
	}

	// Each mount gets its own handles. An outstanding loader can only read its original archives.
	sealed class Archives : IDisposable
	{
		public volatile VpkArchive Primary;
		public volatile VpkArchive Core;

		public byte[] Read( string path )
		{
			var compiled = path + "_c";
			return Primary?.Read( compiled ) ?? Core?.Read( compiled );
		}

		public void Dispose()
		{
			var primary = Primary;
			var core = Core;
			Primary = Core = null;
			core?.Dispose();
			primary?.Dispose();
		}
	}

	sealed class Asset( Func<string, byte[]> read ) : ResourceLoader<GameMount>
	{
		Material ResolveMaterial( string path ) => Host.FindMaterial( RelativePath, path ) is { } uri ? Material.Load( uri ) : null;
		Texture ResolveTexture( string path ) => Host.FindDependency( path ) is { } uri ? Texture.Load( uri, false ) : null;

		protected override object Load()
		{
			var bytes = read( RelativePath );
			if ( bytes is null ) return null;
			return Type switch
			{
				ResourceType.Model => Model.FromVmdl( Path, bytes, read, ResolveMaterial ),
				ResourceType.Material => Host.LoadMaterial( Path, bytes, ResolveTexture ),
				ResourceType.Texture => Texture.FromVtex( bytes ),
				_ => null
			};
		}
	}
}
