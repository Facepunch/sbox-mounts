using System;
using TheSims4.Dbpf;
using TheSims4.Resources;

namespace TheSims4;

/// <summary>The Sims 4 mount: detects the Steam install, indexes all *.package files into a
/// SimsCatalog (package indexes + OBJC/OBJD/STBL only), and registers BuyBuild objects as
/// models. Materials and textures are derived resources resolved lazily by the loaders
/// (ResolveChild), so Mount() stays fast — per-object MODL/MLOD/MATD parsing happens on
/// first model load, not at indexing time.</summary>
public sealed class TheSims4Mount : BaseGameMount
{
	const long AppId = 1222670; // The Sims 4 on Steam

	public override string Ident => "thesims4";
	public override string Title => "The Sims 4";
	public override long? SteamAppId => AppId;

	internal IGameFiles Files { get; private set; }
	internal SimsCatalog Catalog { get; private set; }
	internal PackageSet Packages => Catalog?.Packages;

	protected override void Initialize( InitializeContext context )
	{
		// Steam-only detection, like every shipped mount: the s&box API allowlist prohibits
		// registry and System.IO.File probing that an EA-App fallback would need.
		if ( !context.IsAppInstalled( AppId ) )
			return;

		var steamFs = context.GetFileSystem( AppId );
		if ( steamFs == null )
			return;

		Files = new SteamGameFiles( steamFs );
		IsInstalled = true;
	}

	protected override Task Mount( MountContext context )
	{
		// Open ~2000 package indexes in parallel; everything after this is header-only parsing.
		var rels = Files.EnumeratePackages().ToList();
		var opened = new DbpfPackage[rels.Count];
		var errors = new string[rels.Count];
		Sandbox.Utility.Parallel.ForEach( rels.Select( ( rel, idx ) => ( rel, idx ) ), pair =>
		{
			try { opened[pair.idx] = DbpfPackage.Open( () => Files.Open( pair.rel ), pair.rel ); }
			catch ( Exception ex ) { errors[pair.idx] = "skipping package " + pair.rel + ": " + ex.Message; }
		} );
		foreach ( var error in errors )
			if ( error != null ) Log.Warning( error );

		Catalog = SimsCatalog.BuildFromPackages( opened.Where( p => p != null ).ToList(), Files, msg => Log.Warning( msg ) );
		if ( Catalog.Objects.Count == 0 )
		{
			Log.Warning( "The Sims 4 mount found no catalog objects" );
			return Task.CompletedTask;
		}

		int devOnly = 0;
		foreach ( var obj in Catalog.Objects )
		{
			var loader = new ModelLoader( obj );
			// Objects whose model blocks resolve to no existing MODL (e.g. -bm build-mode
			// variants the game resolves via tuning) stay in the asset browser only.
			bool resolvable = obj.ModelBlocks.Any( k => Packages.Find( k ) != null );
			loader.Flags = ResourceFlags.NeverRagdoll | ( resolvable ? 0 : ResourceFlags.DeveloperOnly );
			if ( !resolvable ) devOnly++;
			// (DeveloperOnly otherwise hides models from the in-game spawnlist.)
			loader.Tags.Add( obj.Name );
			loader.Tags.Add( obj.PackDir );
			context.Add( ResourceType.Model, obj.MountPath, loader );
		}

		if ( devOnly > 0 ) Log.Warning( devOnly + " objects have no resolvable model and are marked DeveloperOnly (asset browser only)" );
		IsMounted = true;
		return Task.CompletedTask;
	}
}
