using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Source1;

partial class RespawnAssets
{
	// Retail pak indices, including common at slot zero, remain stable for shader sets, UI and the disk cache.
	private readonly List<string> _modPaks = [];
	private volatile int[] _modUiPaks = [];
	private readonly ConcurrentDictionary<string, ulong> _modLoadscreenTextures = new( StringComparer.OrdinalIgnoreCase );
	private string[] _modRoots = [];
	private ModPakRule[] _modRules = [];
	private (string Alias, string Target)[] _modAliases = [];
	private readonly HashSet<string> _globalModRules = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<ulong, (int Pak, RPakFile.Asset Asset)> _mapModReplacedAssets = [];
	private readonly HashSet<ulong> _mapModAddedAssets = [];
	private readonly Dictionary<int, List<string>> _mapModLoadscreenOwners = [];
	private int _globalModPakCount;
	private string _activeModMap;

	private string PakPath( int index )
	{
		lock ( _loadLock )
			return index < _paks.Count ? _paks[index] : _modPaks[index - _paks.Count];
	}

	private string StarPakPath( int index, string headerPath )
	{
		if ( index < _paks.Count )
			return $"{_gameDirectory}/{headerPath}";

		// Northstar installs the declared stream as a sibling of its RPak, even for a paks/Win64/... header path.
		var name = Path.GetFileName( headerPath );
		if ( !name.EndsWith( ".starpak", StringComparison.OrdinalIgnoreCase ) || name.Contains( ':' ) )
			throw new InvalidDataException( $"{PakPath( index )}: invalid StarPak name '{headerPath}'." );
		var path = PakPath( index );
		return path[..(path.LastIndexOf( '/' ) + 1)] + name;
	}

	private int FindPreferredMapPakIndex( string mapName )
	{
		var pak = FindPakIndex( mapName );
		if ( pak >= 0 || _modAliases.Length == 0 ) return pak;
		var requested = mapName + ".rpak";
		foreach ( var (alias, target) in _modAliases )
		{
			if ( !alias.Equals( requested, StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( !target.EndsWith( ".rpak", StringComparison.OrdinalIgnoreCase ) ) continue;
			pak = FindPakIndex( target[..^".rpak".Length] );
			if ( pak >= 0 ) return pak;
		}
		return -1;
	}

	private void IndexModPaks( IReadOnlyList<string> modRoots )
	{
		if ( modRoots.Count == 0 ) return;
		_modRoots = [.. modRoots];

		var rules = new List<ModPakRule>();
		var aliases = new List<(string Alias, string Target)>();
		foreach ( var root in modRoots )
		{
			try
			{
				var (modRules, modAliases) = ReadModPakRules( root );
				rules.AddRange( modRules );
				aliases.AddRange( modAliases );
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException )
			{
				Log.Warning( $"{root}/paks/rpak.json: skipping Northstar mod RPak rules: {e.Message}" );
			}
		}
		_modRules = rules.ToArray();
		_modAliases = aliases.ToArray();

		var loaded = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var family in _pakFamilies )
		{
			if ( IsAlwaysLoadedRetailFamily( family ) )
				loaded.Add( family + ".rpak" );
		}
		var globalActive = ResolveGlobalModPaks( loaded );
		_globalModRules.UnionWith( globalActive );
		foreach ( var rule in _modRules.Where( r => globalActive.Contains( r.Path ) ) )
			IndexModPak( rule.Path, mapScoped: false );
		_globalModPakCount = _modPaks.Count;
	}

	private static bool IsAlwaysLoadedRetailFamily( string family ) =>
		family.Equals( "common", StringComparison.OrdinalIgnoreCase )
		|| family.StartsWith( "ui", StringComparison.OrdinalIgnoreCase );

	private HashSet<string> ResolveGlobalModPaks( HashSet<string> loaded )
	{
		var active = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var evaluated = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		bool changed;
		do
		{
			changed = ApplyModPakAliases( loaded );
			foreach ( var rule in _modRules )
			{
				var triggered = rule.Preload || (rule.After is not null && loaded.Contains( rule.After ));
				if ( !triggered || !evaluated.Add( rule.Path ) ) continue;
				if ( !_fileSystem.FileExists( rule.Path ) )
				{
					Log.Warning( $"Northstar RPak declared but missing: {rule.Path}" );
					continue;
				}
				active.Add( rule.Path );
				loaded.Add( Path.GetFileName( rule.Path ) );
				changed = true;
			}
		} while ( changed );
		return active;
	}

	private void RefreshModPaksForMap( string mapName )
	{
		lock ( _loadLock )
		{
			if ( string.Equals( _activeModMap, mapName, StringComparison.OrdinalIgnoreCase ) )
				return;
			DeactivateMapModPaks();
			if ( string.IsNullOrEmpty( mapName ) )
				return;

			var loaded = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			for ( var pak = 0; pak < _paks.Count; pak++ )
			{
				var family = _pakFamilies[pak];
				if ( IsAlwaysLoadedRetailFamily( family ) || pak == _preferredPak || pak == _preferredCommonPak )
					loaded.Add( family + ".rpak" );
			}
			foreach ( var path in _globalModRules )
				loaded.Add( Path.GetFileName( path ) );
			// Northstar requests <map>.rpak, <map>_patch.rpak, and <map>_loadscreen.rpak for the active map.
			loaded.Add( mapName + ".rpak" );
			loaded.Add( mapName + "_patch.rpak" );
			loaded.Add( mapName + "_loadscreen.rpak" );

			var mapActive = ResolveMapModPaks( mapName, loaded );
			var indexedAny = false;
			foreach ( var pakPath in mapActive )
			{
				if ( IndexModPak( pakPath, mapScoped: true ) )
					indexedAny = true;
			}
			if ( indexedAny )
			{
				InvalidateMapModTextures( MapModTouchedAssets() );
				ClearMaterialCaches();
			}
			_activeModMap = mapName;
		}
	}

	private void DeactivateModPaksForMap( string mapName )
	{
		lock ( _loadLock )
		{
			if ( string.Equals( _activeModMap, mapName, StringComparison.OrdinalIgnoreCase ) )
				DeactivateMapModPaks();
		}
	}

	private List<string> ResolveMapModPaks( string mapName, HashSet<string> loaded )
	{
		var active = new List<string>();
		var evaluated = new HashSet<string>( _globalModRules, StringComparer.OrdinalIgnoreCase );
		var rulePaths = _modRules.Select( r => r.Path ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		// Implicit Northstar map paks (<map>_patch.rpak, <map>.rpak, and mod-local alias targets) may omit rpak.json entries.
		var implicitCandidates = new HashSet<string>( StringComparer.OrdinalIgnoreCase )
		{
			mapName + "_patch.rpak",
			mapName + ".rpak",
		};
		bool changed;
		do
		{
			changed = ApplyModPakAliases( loaded, implicitCandidates );
			foreach ( var root in _modRoots )
			{
				foreach ( var fileName in implicitCandidates )
				{
					var candidatePath = $"{root}/paks/{fileName}";
					if ( rulePaths.Contains( candidatePath ) || !evaluated.Add( candidatePath ) ) continue;
					if ( !_fileSystem.FileExists( candidatePath ) ) continue;
					active.Add( candidatePath );
					loaded.Add( fileName );
					changed = true;
				}
			}
			foreach ( var rule in _modRules )
			{
				// Northstar gives Postload priority over a map regex when a manifest declares both.
				var triggered = rule.After is not null
					? loaded.Contains( rule.After )
					: rule.MapScoped && MatchesMap( rule.MapPattern, mapName );
				if ( !triggered || !evaluated.Add( rule.Path ) ) continue;
				if ( !_fileSystem.FileExists( rule.Path ) )
				{
					Log.Warning( $"Northstar RPak declared but missing: {rule.Path}" );
					continue;
				}
				active.Add( rule.Path );
				loaded.Add( Path.GetFileName( rule.Path ) );
				changed = true;
			}
		} while ( changed );
		// Index *_patch.rpak before base map paks and loadscreens last so earlier map-mod assets win GUID collisions.
		return active
			.OrderByDescending( p => p.EndsWith( "_patch.rpak", StringComparison.OrdinalIgnoreCase ) )
			.ThenBy( p => p.EndsWith( "_loadscreen.rpak", StringComparison.OrdinalIgnoreCase ) )
			.ThenBy( p => p, StringComparer.OrdinalIgnoreCase )
			.ToList();
	}

	private bool ApplyModPakAliases( HashSet<string> loaded, HashSet<string> implicitTargets = null )
	{
		var changed = false;
		foreach ( var (alias, target) in _modAliases )
		{
			if ( !loaded.Contains( alias ) ) continue;
			if ( loaded.Add( target ) ) changed = true;
			if ( implicitTargets is not null && implicitTargets.Add( target ) ) changed = true;
		}
		return changed;
	}

	private static readonly TimeSpan MapRegexTimeout = TimeSpan.FromMilliseconds( 250 );

	private static bool MatchesMap( Regex pattern, string mapName )
	{
		try
		{
			return pattern.IsMatch( mapName );
		}
		catch ( RegexMatchTimeoutException )
		{
			Log.Warning( $"Northstar RPak map regex '{pattern}' timed out matching map '{mapName}'; ignoring the rule." );
			return false;
		}
	}

	private bool IndexModPak( string pakPath, bool mapScoped )
	{
		// Read everything from the pak before committing, so a read error leaves the active map and assets untouched.
		var indexedAssets = new List<RPakFile.Asset>();
		var loadscreens = new List<(string Name, ulong Guid)>();
		var hasUiImages = false;
		try
		{
			var pak = new RPakFile( _fileSystem, pakPath );
			foreach ( var asset in pak.Assets )
			{
				if ( asset.Type == Uimg )
				{
					hasUiImages = true;
					continue;
				}
				if ( asset.Type != Matl && asset.Type != Txtr ) continue;
				indexedAssets.Add( asset );
				ReadModLoadscreenEntries( pak, asset, loadscreens );
			}
		}
		catch ( Exception e ) when ( IsPakReadError( e ) )
		{
			Log.Warning( $"{pakPath}: skipping unreadable Northstar RPak: {e.Message}" );
			return false;
		}

		lock ( _loadLock )
		{
			var index = _paks.Count + _modPaks.Count;
			_modPaks.Add( pakPath );
			foreach ( var asset in indexedAssets )
			{
				if ( mapScoped )
					AddMapModAsset( index, asset );
				else
					_assets.TryAdd( asset.Guid, (index, asset) );
			}
			var addedLoadscreens = mapScoped ? new List<string>() : null;
			foreach ( var (name, guid) in loadscreens )
			{
				if ( _modLoadscreenTextures.TryAdd( name, guid ) )
					addedLoadscreens?.Add( name );
			}
			if ( hasUiImages )
				_modUiPaks = [.. _modUiPaks, index];
			if ( addedLoadscreens is { Count: > 0 } )
				_mapModLoadscreenOwners.Add( index, addedLoadscreens );
		}
		return true;
	}

	private void AddMapModAsset( int index, RPakFile.Asset asset )
	{
		if ( _assets.TryGetValue( asset.Guid, out var previous ) )
		{
			// Global mod assets keep priority over map-scoped ones; earlier map mods win duplicates.
			if ( previous.Pak >= _paks.Count || !_mapModReplacedAssets.TryAdd( asset.Guid, previous ) )
				return;
		}
		else if ( !_mapModAddedAssets.Add( asset.Guid ) )
			return;
		_assets[asset.Guid] = (index, asset);
	}

	private void DeactivateMapModPaks()
	{
		lock ( _loadLock )
		{
			var touched = MapModTouchedAssets();
			var hadMapMods = _modPaks.Count > _globalModPakCount || touched.Count > 0;
			foreach ( var (guid, previous) in _mapModReplacedAssets )
				_assets[guid] = previous;
			_mapModReplacedAssets.Clear();
			foreach ( var guid in _mapModAddedAssets )
				_assets.TryRemove( guid, out _ );
			_mapModAddedAssets.Clear();
			foreach ( var names in _mapModLoadscreenOwners.Values )
			{
				foreach ( var name in names )
					_modLoadscreenTextures.TryRemove( name, out _ );
			}
			_mapModLoadscreenOwners.Clear();

			var tailPakIndex = _paks.Count + _globalModPakCount;
			_modUiPaks = _modUiPaks.Where( index => index < tailPakIndex ).ToArray();
			for ( var offset = _globalModPakCount; offset < _modPaks.Count; offset++ )
				ForgetModPak( _paks.Count + offset );
			if ( _modPaks.Count > _globalModPakCount )
				_modPaks.RemoveRange( _globalModPakCount, _modPaks.Count - _globalModPakCount );
			_activeModMap = null;

			if ( hadMapMods )
			{
				InvalidateMapModTextures( touched );
				ClearMaterialCaches();
			}
		}
	}

	private HashSet<ulong> MapModTouchedAssets()
	{
		var touched = new HashSet<ulong>( _mapModReplacedAssets.Keys );
		touched.UnionWith( _mapModAddedAssets );
		return touched;
	}

	private void InvalidateMapModTextures( HashSet<ulong> touched )
	{
		if ( touched.Count == 0 )
			return;
		foreach ( var guid in touched )
			_commonTextures.TryRemove( guid, out _ );
		lock ( _weakTextureCacheLock )
		{
			foreach ( var guid in touched )
				_weakTextures.TryRemove( guid, out _ );
		}
		foreach ( var key in _missingTextures.Keys )
		{
			if ( touched.Contains( key.Guid ) )
				_missingTextures.TryRemove( key, out _ );
		}
	}

	private void ClearMaterialCaches()
	{
		_commonMaterials.Clear();
		_weakMaterials.Clear();
		_effectCards.Clear();
		_waterMaterials.Clear();
		_vcolaWaterMaterials.Clear();
		_slimeMaterials.Clear();
	}

	private void ForgetModPak( int index )
	{
		lock ( _loadLock )
		{
			_extracted.TryRemove( index, out _ );
			_weakMips.TryRemove( index, out _ );
			lock ( _mipCacheLock )
			{
				if ( _strongMips.Remove( index, out var entry ) )
				{
					_mipLru.Remove( entry.Node );
					_strongMipBytes -= entry.Mips.Bytes;
				}
			}
		}
	}

	private static void ReadModLoadscreenEntries( RPakFile pak, RPakFile.Asset asset, List<(string Name, ulong Guid)> entries )
	{
		if ( asset.Type == Txtr && asset.HeaderSize >= TextureHeaderSize )
		{
			var name = pak.ReadString( pak.ReadPointer( asset.Header, 8 ) );
			if ( name is not null && name.StartsWith( "loadscreens/", StringComparison.OrdinalIgnoreCase ) )
				entries.Add( (name, asset.Guid) );
			return;
		}
		if ( asset.Type != Matl || asset.HeaderSize < MaterialHeaderSize ) return;
		var materialName = pak.ReadString( pak.ReadPointer( asset.Header, 0x18 ) );
		if ( materialName is null || !materialName.StartsWith( "loadscreens/", StringComparison.OrdinalIgnoreCase ) ) return;
		var handles = pak.ReadPointer( asset.Header, 0x98 );
		var streaming = pak.ReadPointer( asset.Header, 0xA0 );
		var count = handles.Index == streaming.Index ? (streaming.Offset - handles.Offset) / 8 : 0;
		if ( count <= 0 ) return;
		var bytes = pak.Read( handles, count * 8 );
		for ( var i = 0; i < count; i++ )
		{
			var texture = BinaryPrimitives.ReadUInt64LittleEndian( bytes[(i * 8)..] );
			if ( texture == 0 ) continue;
			entries.Add( (materialName, texture) );
			return;
		}
	}

	private static bool IsPakReadError( Exception e ) => e is IOException or InvalidDataException or ArgumentOutOfRangeException or IndexOutOfRangeException or NotSupportedException;

	private readonly record struct ModPakRule( string Path, bool Preload, bool MapScoped, Regex MapPattern, string After );

	private static void ValidatePakFilename( string manifest, string name )
	{
		if ( name.IndexOfAny( ['/', '\\', ':'] ) >= 0 || !name.EndsWith( ".rpak", StringComparison.OrdinalIgnoreCase ) )
			throw new InvalidDataException( $"{manifest}: invalid RPak filename '{name}'." );
	}

	private (ModPakRule[] Rules, (string Alias, string Target)[] Aliases) ReadModPakRules( string root )
	{
		var directory = $"{root}/paks";
		var manifest = $"{directory}/rpak.json";
		if ( !_fileSystem.FileExists( manifest ) ) return ([], []);

		using var stream = _fileSystem.OpenRead( manifest );
		try
		{
			using var document = JsonDocument.Parse( stream, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip } );
			var rules = new Dictionary<string, ModPakRule>( StringComparer.OrdinalIgnoreCase );
			var aliases = new List<(string Alias, string Target)>();
			foreach ( var section in document.RootElement.EnumerateObject() )
			{
				if ( section.Name is "Preload" or "Postload" )
				{
					foreach ( var item in section.Value.EnumerateObject() )
					{
						var name = item.Name;
						ValidatePakFilename( manifest, name );
						var rule = rules.GetValueOrDefault( name, new ModPakRule( $"{directory}/{name}", false, false, null, null ) );
						rules[name] = section.Name == "Preload"
							? rule with { Preload = item.Value.GetBoolean() }
							: rule with { After = item.Value.GetString() };
					}
				}
				else if ( section.Name == "Atlases" )
				{
					foreach ( var item in section.Value.EnumerateObject() )
					{
						ValidatePakFilename( manifest, item.Name );
						var rule = rules.GetValueOrDefault( item.Name, new ModPakRule( $"{directory}/{item.Name}", false, false, null, null ) );
						rules[item.Name] = rule with { After = rule.After ?? "ui.rpak" };
					}
				}
				else if ( section.Name == "Aliases" )
				{
					foreach ( var item in section.Value.EnumerateObject() )
					{
						ValidatePakFilename( manifest, item.Name );
						var target = item.Value.GetString();
						ValidatePakFilename( manifest, target ?? "" );
						aliases.Add( (item.Name, target) );
					}
				}
				else if ( section.Name.EndsWith( ".rpak", StringComparison.OrdinalIgnoreCase ) )
				{
					// Top-level "<pak>.rpak": "<map regex>" rules are loaded only while the map name matches.
					ValidatePakFilename( manifest, section.Name );
					var pattern = section.Value.GetString();
					if ( string.IsNullOrWhiteSpace( pattern ) )
						throw new InvalidDataException( $"{manifest}: expected a map regex string for '{section.Name}'." );
					Regex mapPattern;
					try
					{
						mapPattern = new Regex( $@"\A(?:{pattern})\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, MapRegexTimeout );
					}
					catch ( ArgumentException e )
					{
						throw new InvalidDataException( $"{manifest}: invalid map regex '{pattern}' for '{section.Name}': {e.Message}", e );
					}
					var rule = rules.GetValueOrDefault( section.Name, new ModPakRule( $"{directory}/{section.Name}", false, false, null, null ) );
					rules[section.Name] = rule with { MapScoped = true, MapPattern = mapPattern };
				}
			}
			var ordered = rules.Values
				.OrderBy( r => r.Path.EndsWith( "_loadscreen.rpak", StringComparison.OrdinalIgnoreCase ) )
				.ThenBy( r => r.Path, StringComparer.OrdinalIgnoreCase )
				.ToArray();
			return (ordered, aliases.ToArray());
		}
		catch ( Exception e ) when ( e is JsonException or InvalidOperationException )
		{
			throw new InvalidDataException( $"{manifest}: invalid Northstar RPak rules: {e.Message}", e );
		}
	}
}
