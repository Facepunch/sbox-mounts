using System;
using TheSims4.Dbpf;
using TheSims4.Resources;
using TheSims4.Textures;

namespace TheSims4;

/// <summary>The Sims 4 mount: detects the Steam install (EA physical fallback), indexes all
/// *.package files into a SimsCatalog, and registers BuyBuild objects as models with
/// material/texture child resources, converted lazily by the loaders in Code/Resource.</summary>
public sealed class TheSims4Mount : BaseGameMount
{
	const long AppId = 1222670; // The Sims 4 on Steam

	public override string Ident => "thesims4";
	public override string Title => "The Sims 4";
	public override long? SteamAppId => AppId;

	internal IGameFiles Files { get; private set; }
	internal SimsCatalog Catalog { get; private set; }
	internal PackageSet Packages => Catalog?.Packages;

	public static string MaterialRelativePath( TgiKey key ) => $"materials/{key.Instance:X16}.vmat";
	public static string TextureRelativePath( TgiKey key ) => $"textures/{key.Instance:X16}.vtex";
	public static string MaterialMountPath( TgiKey key ) => $"mount://thesims4/{MaterialRelativePath( key )}";
	public static string TextureMountPath( TgiKey key ) => $"mount://thesims4/{TextureRelativePath( key )}";

	protected override void Initialize( InitializeContext context )
	{
		if ( context.IsAppInstalled( AppId ) )
		{
			var steamFs = context.GetFileSystem( AppId );
			if ( steamFs != null )
			{
				Files = new SteamGameFiles( steamFs );
				IsInstalled = true;
				return;
			}
		}

		var installDir = ProbePhysicalInstall();
		if ( installDir != null )
		{
			Files = new PhysicalGameFiles( installDir );
			IsInstalled = true;
		}
	}

	static string? ProbePhysicalInstall()
	{
		foreach ( var candidate in PhysicalCandidates() )
		{
			try
			{
				if ( System.IO.Directory.Exists( candidate ) && File.Exists( Path.Combine( candidate, "Game", "Bin", "TS4_x64.exe" ) ) )
					return candidate;
			}
			catch ( Exception ) { }
		}
		return null;
	}

	static List<string> PhysicalCandidates()
	{
		var results = new List<string>();
		try
		{
			using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey( @"SOFTWARE\Electronic Arts\The Sims 4" );
			if ( key != null )
				foreach ( var valueName in key.GetValueNames() )
					if ( key.GetValue( valueName ) is string path && !string.IsNullOrWhiteSpace( path ) )
						results.Add( path );
		}
		catch ( Exception ) { }
		results.Add( @"C:\Program Files\EA Games\The Sims 4" );
		results.Add( @"C:\Program Files\Electronic Arts\The Sims 4" );
		try
		{
			using var steamKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey( @"Software\Valve\Steam" );
			string steamPath = steamKey?.GetValue( "SteamPath" ) as string;
			if ( steamPath != null && System.IO.Directory.Exists( steamPath ) )
			{
				var vdf = Path.Combine( steamPath, "steamapps", "libraryfolders.vdf" );
				if ( File.Exists( vdf ) )
					foreach ( var line in File.ReadLines( vdf ) )
					{
						if ( line.Contains( "\"path\"" ) is false ) continue;
						var parts = line.Split( '"' );
						if ( parts.Length >= 4 )
							results.Add( Path.Combine( parts[3], "steamapps", "common", "The Sims 4" ) );
					}
			}
		}
		catch ( Exception ) { }
		return results;
	}

	protected override Task Mount( MountContext context )
	{
		Catalog = SimsCatalog.Build( Files, msg => Log.Warning( msg ) );
		if ( Catalog.Objects.Count == 0 )
		{
			Log.Warning( "The Sims 4 mount found no catalog objects" );
			return Task.CompletedTask;
		}

		RegisterTextures( context );
		RegisterMaterials( context );
		foreach ( var obj in Catalog.Objects )
		{
			var loader = new ModelLoader( obj );
			loader.Flags = ResourceFlags.DeveloperOnly | ResourceFlags.NeverRagdoll;
			loader.Tags.Add( obj.Name );
			loader.Tags.Add( obj.PackDir );
			context.Add( ResourceType.Model, obj.MountPath, loader );
		}

		IsMounted = true;
		return Task.CompletedTask;
	}

	void RegisterTextures( MountContext context )
	{
		var seen = new HashSet<ulong>();
		foreach ( var obj in Catalog.Objects )
			foreach ( var material in obj.Materials )
			{
				foreach ( var key in new[] { material.Diffuse, material.Alpha, material.Normal, material.Specular } )
				{
					if ( key is not { } tgi || !seen.Add( tgi.Instance ) ) continue;
					if ( !IsSupportedTexture( tgi ) ) continue;
					var loader = new TextureLoader( tgi );
					loader.Flags = ResourceFlags.DeveloperOnly;
					context.Add( ResourceType.Texture, TextureRelativePath( tgi ), loader );
				}
			}
	}

	bool IsSupportedTexture( TgiKey key )
	{
		var hit = Packages.Find( key );
		if ( hit == null ) return false;
		uint type = hit.Value.Entry.Key.Type;
		return type == ResourceTypes.DstImage || type == ResourceTypes.DdsImage || type == ResourceTypes.PngImage;
	}

	/// <summary>Embedded MATD chunks have no TGI of their own in some packages; key those by a
	/// stable hash of their texture/shader identity so registration paths stay unique.</summary>
	internal static TgiKey MaterialKeyFor( ResolvedMaterial material ) => material.MaterialDefinitionKey ?? new TgiKey(
		ResourceTypes.Matd, 0,
		Fnv.Hash32( $"{material.ShaderHash}:{material.Diffuse?.Instance:X16}:{material.Normal?.Instance:X16}:{material.Specular?.Instance:X16}:{material.Alpha?.Instance:X16}" ) );

	void RegisterMaterials( MountContext context )
	{
		var seenPaths = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var obj in Catalog.Objects )
			foreach ( var material in obj.Materials )
			{
				var key = MaterialKeyFor( material );
				string path = MaterialRelativePath( key );
				if ( !seenPaths.Add( path ) ) continue;
				var loader = new MaterialLoader( material );
				loader.Flags = ResourceFlags.DeveloperOnly;
				context.Add( ResourceType.Material, path, loader );
			}
	}
}
