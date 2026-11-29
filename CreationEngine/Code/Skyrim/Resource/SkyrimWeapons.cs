using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// The weapons that are mounted. Most of the game's are others with an enchantment, which aren't.
/// </summary>
public sealed class SkyrimWeapons
{
	const int MaxTemplates = 8;

	/// <summary>Those that are conjured are only seen by their effects.</summary>
	const string BoundWeapons = "meshes/weapons/boundweapons/";

	readonly SkyrimPlugins plugins;
	readonly Dictionary<(string Name, string Model), WeaponForm> forms = [];

	/// <summary>Those that are mounted.</summary>
	public IEnumerable<WeaponForm> All => forms.Values;

	/// <param name="plugins">What has the weapons.</param>
	/// <param name="exists">Whether there's a file.</param>
	/// <param name="isExcluded">Whether one with an editor ID shouldn't be mounted.</param>
	public SkyrimWeapons( SkyrimPlugins plugins, Func<string, bool> exists, Func<string, bool> isExcluded )
	{
		this.plugins = plugins;
		// Some are given out at several strengths.
		foreach ( var weapon in plugins.Weapons.Values.OrderBy( x => !x.IsPlayable ).ThenBy( x => x.FormId ) )
		{
			if ( weapon.IsMelee && weapon.Template == 0 && weapon.Name.Length > 0 && weapon.Model is not null && exists( weapon.Model ) && !weapon.Model.StartsWith( BoundWeapons ) && !isExcluded( weapon.EditorId ) )
				forms.TryAdd( (weapon.Name, weapon.Model), weapon );
		}
	}

	/// <summary>The one that's mounted in place of a weapon, or null if there's none.</summary>
	public WeaponForm Find( WeaponForm weapon )
	{
		for ( int depth = 0; weapon is not null && depth < MaxTemplates; depth++ )
		{
			if ( forms.TryGetValue( (weapon.Name, weapon.Model), out var form ) )
				return form;
			weapon = plugins.Weapons.GetValueOrDefault( weapon.Template );
		}
		return null;
	}

	/// <summary>The path of a weapon's prefab.</summary>
	public static string PrefabPath( WeaponForm weapon ) => $"entities/weapons/{weapon.EditorId.ToLowerInvariant()}.prefab";

	/// <summary>The path of a weapon's model.</summary>
	/// <param name="path">The path of its NIF.</param>
	/// <param name="drawn">Whether it's out of its scabbard.</param>
	public static string ModelPath( string path, bool drawn ) => $"weapons/{(drawn ? "drawn" : "sheathed")}/{path}";

	/// <summary>The path of the sound event for what something sounds like.</summary>
	public static string SoundPath( SoundForm sound ) => $"sounds/{sound.EditorId.ToLowerInvariant()}.sound";

	/// <summary>The path of the model of the arms that hold weapons of a type in first person.</summary>
	public static string ArmsPath( SkyrimWeaponType type ) => $"weapons/arms/{type.ToString().ToLowerInvariant()}";

	/// <summary>The game's material for each surface.</summary>
	public static readonly IReadOnlyDictionary<string, string> Materials = new Dictionary<string, string>
	{
		["default"] = "MaterialStone",
		["flesh"] = "MaterialSkin",
		["wood"] = "MaterialWoodLight",
		["metal"] = "MaterialHeavyMetal",
		["dirt"] = "MaterialDirt",
		["grass"] = "MaterialGrass",
		["glass"] = "MaterialGlass",
		["fabric"] = "MaterialCloth",
		["ceramic"] = "MaterialBottle",
		["water"] = "MaterialWater",
		["ice"] = "MaterialIce",
		["snow"] = "MaterialSnow",
		["sand"] = "MaterialSand",
	};

	/// <summary>The sound of a weapon that hits each surface, where there's one.</summary>
	public IEnumerable<(string Surface, SoundForm Sound)> ImpactSounds( WeaponForm weapon )
	{
		foreach ( var (surface, material) in Materials )
		{
			if ( plugins.Sounds.TryGetValue( plugins.ImpactSound( weapon, material ), out var sound ) )
				yield return (surface, sound);
		}
	}

	/// <summary>Everything that a weapon sounds like.</summary>
	public IEnumerable<SoundForm> SoundsOf( WeaponForm weapon ) =>
		new[] { weapon.SwingSound, weapon.DrawSound, weapon.SheatheSound }.Where( plugins.Sounds.ContainsKey ).Select( x => plugins.Sounds[x] )
			.Concat( ImpactSounds( weapon ).Select( x => x.Sound ) );
}

/// <summary>
/// Builds a weapon's model, without the blood that comes with it.
/// </summary>
public sealed class SkyrimWeaponModelLoader( ArchiveEntry entry, bool drawn ) : ModelLoader( entry )
{
	protected override bool Includes( NifShape shape, SurfaceMaterial surface )
	{
		if ( drawn && shape.Name.StartsWith( "Scb", StringComparison.OrdinalIgnoreCase ) )
			return false;
		return base.Includes( shape, surface ) && (surface as SkyrimMaterial)?.Color?.Replace( '\\', '/' ).Contains( "textures/blood/", StringComparison.OrdinalIgnoreCase ) != true;
	}
}

/// <summary>
/// A sound file.
/// </summary>
public sealed class SoundLoader( ArchiveEntry entry ) : ResourceLoader<CreationMount>
{
	protected override object Load() => SoundFile.FromWav( Path, entry.Read(), new SoundFile.LoadOptions { Loop = false } );
}

/// <summary>
/// What something sounds like.
/// </summary>
/// <param name="sound">What it sounds like.</param>
/// <param name="files">The paths of those of its files that there are.</param>
public sealed class SkyrimSoundLoader( SoundForm sound, string[] files ) : ResourceLoader<CreationMount>
{
	protected override object Load() => new SoundEvent
	{
		Sounds = files.Select( x => SoundFile.Load( $"mount://{Host.Ident}/{x}.vsnd" ) ).ToList(),
		SelectionMode = SoundEvent.SoundSelectionMode.Random,
		Volume = new RangedFloat( sound.Volume - sound.VolumeVariance, sound.Volume ),
		Pitch = new RangedFloat( sound.Pitch - sound.PitchVariance, sound.Pitch + sound.PitchVariance ),
	};
}
