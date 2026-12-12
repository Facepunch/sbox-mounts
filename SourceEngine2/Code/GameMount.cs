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

	protected virtual string[] DependencyArchives => ["game/core/pak01_dir.vpk"];

	/// <summary>The Steam application that provides the content.</summary>
	public abstract override long? SteamAppId { get; }

	/// <summary>Resolve shared Valve shaders and preserve native shader paths.</summary>
	protected virtual string ResolveShader( string shader ) => shader switch
	{
		"vr_standard.vfx" or "vr_complex.vfx" => "shaders/standard.shader",
		"vr_black_unlit.vfx" => "shaders/cs2/black_unlit.shader",
		"vr_skin.vfx" => "shaders/skin.shader",
		"vr_eyeball.vfx" => "shaders/eyeball.shader",
		"vr_wireframe_hologram.vfx" => "shaders/hlvr/wireframe_hologram.shader",
		"vr_energy_field.vfx" => "shaders/hlvr/energy_field.shader",
		"vr_tarps.vfx" => "shaders/hlvr/tarp.shader",
		"vr_cilia.vfx" => "shaders/hlvr/cilia.shader",
		"vr_xen_foliage.vfx" => "shaders/hlvr/xen_foliage.shader",
		"vr_monitor.vfx" => "shaders/hlvr/monitor.shader",
		"vr_hud_panel.vfx" => "shaders/hlvr/hud_panel.shader",
		"vr_item_counter.vfx" => "shaders/hlvr/item_counter.shader",
		"vr_power_cables.vfx" => "shaders/hlvr/power_cables.shader",
		"vr_simple_markable.vfx" => "shaders/hlvr/simple_markable.shader",
		"refract.vfx" or "refract_onesided.vfx" => "shaders/source2/refract.shader",
		"vr_bloody_simple.vfx" => "shaders/hlvr/bloody_simple.shader",
		"vr_simple_2layer_parallax.vfx" => "shaders/hlvr/simple_2layer_parallax.shader",
		"vr_simple_3layer_parallax.vfx" => "shaders/hlvr/simple_3layer_parallax.shader",
		"vr_simple_2way_blend.vfx" => "shaders/hlvr/simple_2way_blend.shader",
		"vr_simple_blend_to_triplanar.vfx" or "vr_simple_blend_to_xen_membrane.vfx" => "shaders/hlvr/simple_blend_to_triplanar.shader",
		"vr_simple.vfx" => "shaders/hlvr/simple.shader",
		"vr_simple_liquid.vfx" => "shaders/cs2/simple_liquid.shader",
		"vr_glass.vfx" => "shaders/hlvr/glass.shader",
		"vr_glass_markable.vfx" => "shaders/hlvr/markable_glass.shader",
		"standard_lit.vfx" => "shaders/artifact/standard_lit.shader",
		"simple.vfx" => "shaders/simple.shader",
		"sky.vfx" => "shaders/sky.shader",
		"generic.vfx" => "shaders/source2/generic_surface.shader",
		"hero.vfx" or "hero_underlords.vfx" => "shaders/dota/hero.shader",
		"global_lit_simple.vfx" => "shaders/dota/global_lit.shader",
		"crystal.vfx" => "shaders/dota/crystal.shader",
		"multiblend.vfx" => "shaders/dota/multiblend.shader",
		"vr_unlit.vfx" or "unlit.vfx" => "shaders/unlit.shader",
		_ when shader.EndsWith( ".vfx", StringComparison.OrdinalIgnoreCase ) => "shaders/standard.shader",
		_ => shader
	};

	protected virtual string FindDependency( string path ) => GetByPath( $"mount://{Ident}/{path}" )?.Path;

	string FindMaterial( string modelPath, string path ) => FindDependency( path ) ?? FindMaterialFallback( modelPath, path );

	// Some shipped models reference materials that moved. Try game-specific aliases after the authored path.
	protected virtual string FindMaterialFallback( string modelPath, string path ) => null;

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
		archives = new Archives();
		archives.Sources.Add( OpenArchive( ContentPath ) );
		foreach ( var path in DependencyArchives )
			if ( files.FileExists( path ) ) archives.Sources.Add( OpenArchive( path ) );

		for ( int i = 0; i < archives.Sources.Count; i++ )
			Register( context, archives.Sources[i].Files, archives.Read, i );
	}

	VpkArchive OpenArchive( string path ) => new( path, name => files.OpenRead( name ) );

	void Register( MountContext context, IEnumerable<string> paths, Func<string, byte[]> read, int archiveIndex = 0 )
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

			if ( !type.HasValue || path.StartsWith( "panorama/", StringComparison.OrdinalIgnoreCase ) || (archiveIndex > 0 && archives.IsShadowed( path, archiveIndex )) ) continue;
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
		public readonly List<VpkArchive> Sources = new();
		volatile bool disposed;

		public bool IsShadowed( string path, int archiveIndex )
		{
			for ( int i = 0; i < archiveIndex; i++ )
				if ( Sources[i].Contains( path ) ) return true;
			return false;
		}

		public byte[] Read( string path )
		{
			if ( disposed ) return null;
			var compiled = path + "_c";
			foreach ( var archive in Sources )
				if ( archive.Read( compiled ) is { } bytes ) return bytes;
			return null;
		}

		public void Dispose()
		{
			disposed = true;
			foreach ( var archive in Sources ) archive.Dispose();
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
