using System;

namespace Doom.Wad;

/// <summary>The frames an animated surface shows, starting with its own, and how long each is shown.</summary>
public sealed class TextureCycle( string[] frames, int tics, int start = 0 )
{
	public int Tics => tics;
	public IEnumerable<string> Frames
	{
		get
		{
			for ( int i = start; i < frames.Length; i++ ) yield return frames[i];
			for ( int i = 0; i < start; i++ ) yield return frames[i];
		}
	}
}

/// <summary>
/// The WADs a level or resource is resolved against, highest priority first: a PWAD, then the IWAD
/// it was made for. Doom itself resolves every name to the last loaded lump, so a PWAD's lumps
/// override the IWAD's. This mirrors that without merging the WADs.
/// </summary>
public sealed class WadStack
{
	internal IReadOnlyDictionary<int, ThingType> Decorations { get; }
	internal Dehacked Patch { get; }
	internal AmmoPool[] Ammo => Patch.Ammo;
	private (Dictionary<string, MapInfo> Maps, List<string> Episodes)? mapInfo;
	private (Dictionary<string, MapInfo> Maps, List<string> Episodes) UMapInfo => mapInfo ??= MapInfo.Read( Wads );
	private Dictionary<string, MapInfo> MapInfos => UMapInfo.Maps;
	internal MapInfo Info( string map ) => MapInfos.GetValueOrDefault( map );

	internal MapData FindMap( string name ) => Wads.Select( wad => wad.Maps.Get( name ) ).FirstOrDefault( map => map is not null );

	/// <summary>The WAD's own maps and its UMAPINFO episodes, with every map their exits lead to.</summary>
	internal IReadOnlyList<MapData> CampaignMaps => field ??= FindCampaignMaps();

	private MapData[] FindCampaignMaps()
	{
		var found = new List<string>();
		foreach ( var start in UMapInfo.Episodes.Concat( Primary.Maps.Unique.Select( map => map.Name ) ) )
			Visit( start );
		return found.Select( FindMap ).ToArray();

		void Visit( string name )
		{
			if ( name is null || found.Contains( name ) || FindMap( name ) is null ) return;
			found.Add( name );
			Visit( NextMap( name, false ) );
			Visit( NextMap( name, true ) );
		}
	}

	/// <summary>
	/// Where an exit leads, or null when it ends the episode. Vanilla's order only goes through this WAD's own maps.
	/// </summary>
	internal string NextMap( string current, bool secret )
	{
		var info = Info( current );
		if ( (secret ? info?.NextSecret : info?.Next) is { } named ) return named;
		if ( info?.Ending is not null ) return null;
		var next = DefaultNextMap( current, secret );
		return Primary.Maps.Contains( next ) ? next : null;
	}

	private static string DefaultNextMap( string current, bool secret )
	{
		if ( current.Length == 5 && current.StartsWith( "MAP", StringComparison.Ordinal )
			&& int.TryParse( current.AsSpan( 3 ), out var number ) )
		{
			int target = (number, secret) switch
			{
				(15, true) => 31,
				(31, true) => 32,
				(31 or 32, false) => 16,
				(>= 1 and < 30, false) => number + 1,
				_ => 0
			};
			if ( target != 0 ) return $"MAP{target:00}";
		}
		else if ( current is ['E', >= '1' and <= '4', 'M', >= '1' and <= '9'] )
		{
			int target = (current[3], secret) switch
			{
				(_, true) => 9,
				('9', false) => current[1] switch { '1' => 4, '2' => 6, '3' => 7, _ => 3 },
				(< '8', false) => current[3] - '0' + 1,
				_ => 0
			};
			if ( target != 0 ) return $"E{current[1]}M{target}";
		}

		return null;
	}

	internal int BossActorId( string actor )
	{
		if ( actor.StartsWith( "Deh_Actor_", StringComparison.OrdinalIgnoreCase ) && int.TryParse( actor.AsSpan( 10 ), out int slot ) )
			return Patch.ActorId( slot );
		return actor.ToLowerInvariant() switch
		{
			"baronofhell" => 3003, "cyberdemon" => 16, "spidermastermind" => 7, "fatso" => 67, "arachnotron" => 68, _ => 0
		};
	}

	private static readonly string[] DefaultEndPictures = ["CREDIT", "HELP2", "BOSSBACK", "VICTORY2", "ENDPIC", "PFUB1", "PFUB2", "END0", "END1", "END2", "END3", "END4", "END5", "END6"];
	private static readonly string[] HudFont = Enumerable.Range( '!', '_' - '!' + 1 ).Select( i => $"STCFN{i:000}" ).ToArray();
	internal IEnumerable<string> MusicNames => MapInfos.Values.Select( m => m.Music ).Concat( MapInfos.Values.Select( m => m.InterMusic ) ).Where( n => n is not null ).Distinct();
	internal IEnumerable<string> Backdrops => MapInfos.Values.Select( m => m.InterBackdrop ).Where( n => n is not null )
		.Concat( ["FLOOR4_8", "SFLR6_1", "MFLR8_4", "MFLR8_3", "RROCK17", "FLOOR4_6", "SLIME16", "RROCK14", "RROCK07", "RROCK13", "RROCK19"] ).Distinct();
	internal IEnumerable<string> EndPictures => MapInfos.Values.Select( m => m.Ending ).OfType<MapEnding.Picture>().Select( p => p.Name ).Concat( DefaultEndPictures ).Concat( HudFont ).Distinct();

	internal Lump InvulnerabilityMap => FindLump( "COLORMAP" ) is { Size: >= 33 * 256 } map ? map : null;

	private Dictionary<(bool IsTexture, string Name), TextureCycle> _animations;
	private readonly bool ownsAllSurfaces;

	public WadStack( IReadOnlyList<WadFile> wads, IReadOnlyList<TextureAnimation> defaultAnimations )
	{
		if ( wads.Count == 0 ) throw new ArgumentException( "A WAD stack needs at least one WAD.", nameof( wads ) );

		Wads = wads;
		ownsAllSurfaces = wads.Count == 1 || wads.Take( wads.Count - 1 ).Any( w => w.FindLump( "PLAYPAL" ) is not null || w.FindLump( "COLORMAP" ) is { Size: >= 32 * 256 } || w.FindLump( "ANIMATED" ) is not null );
		DefaultAnimations = defaultAnimations;
		Patch = new Dehacked( this );
		Decorations = Patch.Decorations();
	}

	/// <summary>Highest priority first.</summary>
	public IReadOnlyList<WadFile> Wads { get; }

	internal IEnumerable<T> Entries<T>( Func<WadFile, NamedList<T>> select, Func<T, string> name ) where T : class
	{
		if ( Wads.Count == 1 ) return select( Primary ).Unique;
		return Wads.SelectMany( layer => select( layer ).Unique ).DistinctBy( name, StringComparer.OrdinalIgnoreCase );
	}

	/// <summary>The WAD this stack belongs to.</summary>
	public WadFile Primary => Wads[0];

	/// <summary>Used when no WAD in the stack has an ANIMATED lump.</summary>
	public IReadOnlyList<TextureAnimation> DefaultAnimations { get; }

	/// <summary>PLAYPAL palette 0 from the highest priority WAD that has one.</summary>
	internal Lazy<Palette> PaletteSource => field ??= Wads.Select( w => w.FirstPalette ).FirstOrDefault( p => p is not null );
	public Palette Palette => PaletteSource?.Value;

	internal Lump FindLump( string name ) => Find( name, static (w, key) => w.FindLump( key ), out _ );

	public Flat FindFlat( string name, out WadFile owner ) => Find( name, static (w, key) => w.Flats.Get( key ), out owner );

	public WallTexture FindTexture( string name, out WadFile owner ) => Find( name, static (w, key) => w.Textures.Get( key ), out owner );

	public DmxSound FindSound( string name, out WadFile owner ) => Find( name, static (w, key) => w.Sounds.Get( key ), out owner );

	// A material belongs to the active mod if any layer changes its palette, frame list or pixels.
	// Otherwise maps can share the base game's registered material and GPU texture.
	internal WadFile SurfaceOwner( string name, bool wall )
	{
		if ( ownsAllSurfaces ) return Primary;
		var iwad = Wads[^1];

		var frames = GetAnimation( wall, name )?.Frames;
		for ( int i = 0; i < Wads.Count - 1; i++ )
		{
			var layer = Wads[i];
			if ( frames is null )
			{
				if ( ChangesFrame( layer, name ) ) return Primary;
			}
			else
			{
				foreach ( var frame in frames )
					if ( ChangesFrame( layer, frame ) ) return Primary;
			}
		}
		return iwad;

		bool ChangesFrame( WadFile layer, string frame )
		{
			if ( !wall ) return layer.Flats.Contains( frame );
			if ( layer.Textures.Contains( frame ) ) return true;
			var texture = iwad.Textures.Get( frame );
			if ( texture is null ) return false;
			foreach ( var part in texture.Patches )
			{
				if ( PictureLump( layer, part.PatchName ) is not null )
					return true;
			}
			return false;
		}
	}

	/// <summary>
	/// A patch for a wall texture. Doom resolves patches by lump name, so a lump outside
	/// the P_START/P_END markers counts too.
	/// </summary>
	public Patch FindPatch( string name )
	{
		for ( int i = 0; i < Wads.Count; i++ )
		{
			var wad = Wads[i];
			if ( PictureLump( wad, name ) is not { } lump ) continue;
			return lump.Kind switch
			{
				LumpKind.Patch => wad.Patches.Get( name ),
				LumpKind.Sprite => wad.Sprites.Get( name ),
				_ => new Patch( lump )
			};
		}

		return null;
	}

	private static Lump PictureLump( WadFile wad, string name ) =>
		name is not null && wad.FindLump( name ) is { Size: > 8, Kind: LumpKind.Patch or LumpKind.Sprite or LumpKind.Unknown } lump ? lump : null;

	/// <summary>Finds the lump drawing a sprite frame, using the all-angles picture when the requested view is absent.</summary>
	public bool TryFindSpriteFrame( string sprite, char frame, int rotation, out SpriteFrame result )
	{
		for ( int i = 0; i < Wads.Count; i++ )
		{
			var wad = Wads[i];
			if ( wad.TryGetSpriteFrame( sprite, frame, rotation, out result ) || wad.TryGetSpriteFrame( sprite, frame, 0, out result ) )
				return true;
		}

		result = default;
		return false;
	}

	/// <summary>
	/// The frames a flat or wall texture cycles through, starting at itself, or null if it doesn't
	/// animate. Doom advances every animated surface on one shared clock, so a surface using the
	/// second frame of an animation is always one frame ahead of one using the first.
	/// </summary>
	public TextureCycle GetAnimation( bool isTexture, string name )
	{
		if ( _animations is null )
		{
			var animations = new Dictionary<(bool, string), TextureCycle>();
			var definitions = Wads.Select( TextureAnimations.ReadAnimated ).FirstOrDefault( a => a is not null ) ?? DefaultAnimations;

			foreach ( var definition in definitions )
			{
				var frames = Wads.Select( w => definition.IsTexture
					? w.Textures.NamesBetween( definition.First, definition.Last )
					: w.Flats.NamesBetween( definition.First, definition.Last ) ).FirstOrDefault( names => names is not null );
				if ( frames is null ) continue;

				for ( int i = 0; i < frames.Length; i++ )
					animations[(definition.IsTexture, frames[i])] = new TextureCycle( frames, definition.Tics, i );
			}

			_animations = animations;
		}

		return _animations.GetValueOrDefault( (isTexture, name) );
	}

	private T Find<T>( string name, Func<WadFile, string, T> lookup, out WadFile owner ) where T : class
	{
		for ( int i = 0; i < Wads.Count; i++ )
		{
			var wad = Wads[i];
			if ( lookup( wad, name ) is { } found )
			{
				owner = wad;
				return found;
			}
		}

		owner = null;
		return null;
	}
}
