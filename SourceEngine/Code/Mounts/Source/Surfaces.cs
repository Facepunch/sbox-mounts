using System;

namespace Source1;

public abstract partial class SourceGameMount
{
	internal static readonly string[] SurfaceSoundKeys =
		["stepleft", "stepright", "bulletimpact", "impacthard", "impactsoft", "scraperough", "scrapesmooth", "break"];

	private readonly HashSet<string> missingSurfaces = new( StringComparer.OrdinalIgnoreCase );

	private string SurfaceResourceName( string name ) => $"{Ident}_{Uri.EscapeDataString( name.ToLowerInvariant() )}";
	private string FootstepResourcePath( string name, int volume ) => $"sounds/footsteps/{SurfaceResourceName( name )}_{volume}.sound";
	private static int FootstepVolume( SourceSurfaceDefinition surface ) => surface.GameMaterial switch
	{
		'D' => 55,
		'V' => 70,
		_ => 50
	};

	private void MountSurfaces( MountContext context, FileIndex files )
	{
		missingSurfaces.Clear();
		files.Surfaces.Clear();
		files.SurfaceSounds.Clear();
		const string manifest = "scripts/surfaceproperties_manifest.txt";
		if ( !files.Files.ContainsKey( manifest ) )
			return;

		foreach ( var path in ScriptManifest.Read( files.Files[manifest].ReadText(), manifest, "surfaceproperties_manifest", "file" ) )
		{
			if ( !files.Files.ContainsKey( path ) )
			{
				Log.Trace( $"{Title}: surface manifest references missing script '{path}'; those definitions were not imported." );
				continue;
			}
			SourceSurfaceDefinition.Parse( files.Files[path].ReadText(), path, files.Surfaces, message => Log.Trace( message ) );
		}

		var wanted = files.Surfaces.Values.SelectMany( surface => SurfaceSoundKeys.Select( key => surface.Parameters.String( key ) ) )
			.Where( name => !string.IsNullOrWhiteSpace( name ) ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		wanted.Add( "Player.AmbientUnderWater" );
		var scripts = new Dictionary<string, (VmtNode Root, string Path)>( StringComparer.OrdinalIgnoreCase );
		const string soundsManifest = "scripts/game_sounds_manifest.txt";
		try
		{
			if ( wanted.Count > 0 && files.Files.ContainsKey( soundsManifest ) )
			{
				foreach ( var path in ScriptManifest.Read( files.Files[soundsManifest].ReadText(), soundsManifest, "game_sounds_manifest", "precache_file", "declare_file", "preload_file" ) )
				{
					if ( !files.Files.ContainsKey( path ) )
					{
						Log.Trace( $"{Title}: sound manifest references missing script '{path}'; its surface sounds were not imported." );
						continue;
					}
					try
					{
						foreach ( var root in ScriptManifest.Parse( files.Files[path].ReadText(), path, message => Log.Trace( message ) ) )
							if ( root.IsBlock && wanted.Contains( root.Name ) )
								scripts.TryAdd( root.Name, (root, path) );
					}
					catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
					{
						Log.Trace( $"{Title}: surface sounds from '{path}' were not imported: {e.Message}" );
					}
				}
			}
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
		{
			Log.Trace( $"{Title}: surface sound manifest could not be imported: {e.Message} Physical surface properties remain available." );
		}
		foreach ( var name in wanted )
		{
			try
			{
				SourceSoundDefinition definition;
				if ( scripts.TryGetValue( name, out var script ) )
					definition = SourceSoundDefinition.Parse( script.Root, script.Path );
				else if ( name.EndsWith( ".wav", StringComparison.OrdinalIgnoreCase ) || name.EndsWith( ".mp3", StringComparison.OrdinalIgnoreCase ) || name.EndsWith( ".ogg", StringComparison.OrdinalIgnoreCase ) )
					definition = SourceSoundDefinition.Parse(
						new VmtNode( name, null, [new VmtNode( "wave", name, null )] ), manifest );
				else
				{
					Log.Trace( $"{Title}: surface sound '{name}' has no sound-script definition; that sound slot will be empty." );
					continue;
				}
				// A Surface has one step sound per foot and no speaker model. Use the default actor.
				if ( ResolveSurfaceSound( definition.ForGender( "male" ) ) is { } sound )
					files.SurfaceSounds[name] = sound;
			}
			catch ( Exception e ) when ( e is InvalidDataException or NotSupportedException )
			{
				Log.Trace( $"{Title}: surface sound '{name}' was not imported: {e.Message}" );
			}
		}

		foreach ( var sound in files.SurfaceSounds.Values )
			context.Add( ResourceType.GameResource, $"sounds/surfaces/{SurfaceResourceName( sound.Name )}.sound", new SurfaceSoundLoader( sound ) );
		var footsteps = new HashSet<string>( StringComparer.Ordinal );
		foreach ( var material in files.Surfaces.Values.Select( s => SourceSurfaceImpact.FromMaterial( s.GameMaterial ) ).OfType<SourceSurfaceImpact.Kind>().Distinct() )
			context.Add( ResourceType.PrefabFile, SourceSurfaceImpactLoader.PrefabPath( material ), new SourceSurfaceImpactLoader( material ) );
		foreach ( var surface in files.Surfaces.Values )
		{
			var resource = $"surfaces/{SurfaceResourceName( surface.Name )}.surface";
			context.Add( ResourceType.GameResource, resource, new SourceSurfaceLoader( surface, MountSurfaceImpact( context, resource ) ) );
			foreach ( var key in new[] { "stepleft", "stepright" } )
			{
				var name = surface.Parameters.String( key );
				if ( string.IsNullOrWhiteSpace( name ) || !files.SurfaceSounds.TryGetValue( name, out var sound ) )
					continue;
				var level = FootstepVolume( surface );
				var path = FootstepResourcePath( name, level );
				if ( !footsteps.Add( path ) ) continue;
				var volume = level / 100.0f;
				context.Add( ResourceType.GameResource, path,
					new SurfaceSoundLoader( sound with { Volume = (volume, volume) } ) );
			}
		}
	}

	internal SourceSoundDefinition ResolveSurfaceSound( SourceSoundDefinition definition, string contentRoot = "" )
	{
		HashSet<string> missing = null;
		for ( var i = 0; i < definition.Waves.Count; ++i )
		{
			var wave = definition.Waves[i];
			if ( FindContentFile( index, wave, contentRoot ) is null )
				(missing ??= new( StringComparer.OrdinalIgnoreCase )).Add( wave );
		}
		if ( missing is null )
			return definition;
		var available = definition.Waves.Where( wave => !missing.Contains( wave ) ).ToArray();
		var outcome = available.Length > 0 ? "Only available variants will be used." : "That sound slot will be empty.";
		Log.Trace( $"{Title}: surface sound '{definition.Name}' from '{definition.SourcePath}' references missing waves: {string.Join( ", ", missing )}. {outcome} Physical surface properties remain available." );
		return available.Length > 0 ? definition with { Waves = available } : null;
	}

	/// <summary>The gamematerial of one of this mount's surfaces, by the name it is registered under; '\0' for any other surface.</summary>
	internal char SurfaceGameMaterial( Surface surface )
	{
		var name = surface?.ResourceName;
		var prefix = $"{Ident}_";
		if ( name is null || !name.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) ) return '\0';
		return index.Surfaces.TryGetValue( Uri.UnescapeDataString( name[prefix.Length..] ), out var definition ) ? definition.GameMaterial : '\0';
	}

	/// <summary>
	/// A game's own effects for a shot hitting a surface, such as Titanfall's impact tables, by table name (null for the game's
	/// default) and whether the local player fired it. False leaves the Source impact to play.
	/// </summary>
	internal virtual bool PlayImpact( in BaseCombatWeapon.ShotEffect shot, string table, bool attacker ) => false;

	/// <summary>
	/// A game's own impact prefab for shots striking the surface at <paramref name="surface"/> (Titanfall's impact tables),
	/// registered while mounting; null keeps the Source one (<see cref="SourceSurfaceImpact"/>).
	/// </summary>
	private protected virtual string MountSurfaceImpact( MountContext context, string surface ) => null;

	internal Surface GetSurface( string name, string source )
	{
		if ( string.IsNullOrWhiteSpace( name ) || !index.Surfaces.ContainsKey( name ) )
		{
			if ( missingSurfaces.Add( name ?? "" ) )
				Log.Trace( $"{source}: Source surface '{name}' is unavailable in {Title}; using the default surface." );
			if ( !index.Surfaces.ContainsKey( "default" ) )
				return Surface.FindByName( "default" )
					?? throw new InvalidOperationException( $"{source}: the engine default physics surface is not loaded." );
			name = "default";
		}
		var path = $"mount://{Ident}/surfaces/{SurfaceResourceName( name )}.surface";
		return GameResource.Load<Surface>( path )
			?? throw new InvalidOperationException( $"{source}: mounted surface '{path}' could not be loaded." );
	}

	internal string GetSurfaceBindingName( string name, string source )
	{
		var surface = GetSurface( name, source );
		return MountUtility.IsMountPath( surface.ResourcePath ) ? surface.ResourcePath : surface.ResourceName;
	}

	internal SoundEvent GetSurfaceFootstep( SourceSurfaceDefinition surface, string key )
	{
		var name = surface.Parameters.String( key );
		return string.IsNullOrWhiteSpace( name ) ? null
			: GetSurfaceSound( name, FootstepResourcePath( name, FootstepVolume( surface ) ) );
	}

	internal SoundEvent GetSurfaceSound( string name, string resourcePath = null )
	{
		if ( string.IsNullOrWhiteSpace( name ) || !index.SurfaceSounds.ContainsKey( name ) )
			return null;
		var path = $"mount://{Ident}/{resourcePath ?? $"sounds/surfaces/{SurfaceResourceName( name )}.sound"}";
		var sound = GameResource.Load<SoundEvent>( path );
		if ( sound is null )
			Log.Trace( $"{Title}: surface sound '{name}' could not be loaded; its sound slot will be empty. Physical surface properties remain available." );
		return sound;
	}
}
