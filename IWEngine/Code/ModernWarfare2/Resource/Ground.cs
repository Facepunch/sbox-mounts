using IWEngine.ModernWarfare2.Formats;

namespace IWEngine.ModernWarfare2;

/// <summary>What things hit, as the game counts it: the effects and sounds of bullets and explosions go by the kind of ground.</summary>
static class Ground
{
	/// <summary>The rows of the game's table of effects.</summary>
	public const int Small = 0, Large = 2, Pellets = 4, Piercing = 6, Grenade = 9, Rocket = 10;
	const string Mark = "mw2_";

	/// <summary>What the engine has that's closest to each kind, for steps and things that bump into it.</summary>
	static string CloseTo( string ground ) => ground switch
	{
		"bark" or "wood" => "wood",
		"cloth" or "carpet" or "cushion" => "fabric",
		"dirt" or "mud" or "sand" or "gravel" or "snow" => "dirt",
		"foliage" or "grass" => "grass",
		"glass" or "ice" => "glass",
		"metal" or "paintedmetal" => "metal",
		"paper" => "cardboard",
		"ceramic" => "ceramic",
		"plastic" => "plastic",
		"rubber" => "rubber",
		"water" => "water",
		"flesh" or "fruit" => "flesh",
		_ => "default"
	};

	static string PathOf( int ground ) => $"surfaces/{Mark}{ZoneWeapon.Grounds[ground]}.surface";

	public static void Register( MountContext context )
	{
		for ( int i = 0; i < ZoneWeapon.Grounds.Length; i++ ) context.Add( ResourceType.GameResource, PathOf( i ), new Loader( ZoneWeapon.Grounds[i] ) );
	}

	/// <summary>One for a part of a level.</summary>
	public static Surface Get( int ground ) => GameResource.Load<Surface>( $"mount://{GameMount.Id}/{PathOf( ground < ZoneWeapon.Grounds.Length ? ground : 0 )}" ) ?? Surface.FindByName( "default" );

	/// <summary>The kind of ground that something is, also if it isn't from the game.</summary>
	public static string Of( Surface surface )
	{
		var name = surface?.ResourceName?.ToLowerInvariant() ?? "";
		if ( name.StartsWith( Mark ) ) return name[Mark.Length..] is "default" ? "concrete" : name[Mark.Length..];
		foreach ( var ground in ZoneWeapon.Grounds ) if ( ground != "default" && name.Contains( ground ) ) return ground;
		return name.Contains( "fabric" ) ? "cloth" : name.Contains( "cardboard" ) ? "paper" : name.Contains( "tile" ) ? "ceramic" : "concrete";
	}

	/// <summary>The game's name for a hit on it, or null.</summary>
	public static string EffectOf( GameMount mount, int row, string ground )
	{
		int at = Array.IndexOf( ZoneWeapon.Grounds, ground );
		if ( mount?.Impacts is not { } table || row >= table.Length || at < 0 ) return null;
		return table[row][at] ?? table[row][Array.IndexOf( ZoneWeapon.Grounds, "concrete" )];
	}

	sealed class Loader( string ground ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			var close = Surface.FindByName( CloseTo( ground ) );
			var made = new Surface { Description = ground };
			if ( close is null ) return made;
			made.BaseSurface = close.ResourcePath;
			(made.Friction, made.Elasticity, made.Density) = (close.Friction, close.Elasticity, close.Density);
			(made.AudioSurface, made.SoundCollection, made.PrefabCollection) = (close.AudioSurface, close.SoundCollection, close.PrefabCollection);
			return made;
		}
	}
}
