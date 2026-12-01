namespace CreationEngine.Formats;

public enum SkyrimWeaponType
{
	Unarmed = 0,
	Sword = 1,
	Dagger = 2,
	WarAxe = 3,
	Mace = 4,
	Greatsword = 5,
	/// <summary>Battleaxes and warhammers.</summary>
	BattleAxe = 6,
	Bow = 7,
	Staff = 8,
	Crossbow = 9,
}

/// <summary>
/// A weapon.
/// </summary>
public sealed class WeaponForm
{
	public uint FormId;
	public string EditorId = "", Name = "";
	public SkyrimWeaponType Type;

	/// <summary>Normalized path, or null.</summary>
	public string Model;

	/// <summary>The static that's seen in first person, or zero if it's the same.</summary>
	public uint FirstPersonModel;

	/// <summary>The weapon that this is an enchanted one of, or zero.</summary>
	public uint Template;

	/// <summary>What it's enchanted with, or zero.</summary>
	public uint Enchantment;

	public int Damage, Value;
	public float Speed = 1, Reach = 1;

	/// <summary>How far away actors shoot it from at most.</summary>
	public float Range;

	/// <summary>Whether players can have it.</summary>
	public bool IsPlayable = true;
	public bool CanDrop = true;

	// Forms of what it sounds like, or zero.
	public uint AttackSound, SwingSound, DrawSound, SheatheSound, Impacts;

	public bool IsMelee => Type is >= SkyrimWeaponType.Sword and <= SkyrimWeaponType.BattleAxe;
	public bool IsRanged => Type is SkyrimWeaponType.Bow or SkyrimWeaponType.Staff or SkyrimWeaponType.Crossbow;
}

/// <summary>
/// What something sounds like.
/// </summary>
/// <param name="EditorId">The name it's known by in the editor.</param>
/// <param name="Files">Normalized paths of the sounds to pick from.</param>
/// <param name="Volume">How loud it is, from zero to one.</param>
/// <param name="VolumeVariance">How much quieter it can be.</param>
/// <param name="Pitch">How fast it's played.</param>
/// <param name="PitchVariance">How much faster or slower it can be.</param>
public sealed record SoundForm( string EditorId, string[] Files, float Volume, float VolumeVariance, float Pitch, float PitchVariance );

public sealed partial class SkyrimPlugins
{
	const uint NonPlayableRecord = 1 << 2;
	const int CannotDrop = 1 << 3, NonPlayable = 1 << 7;

	readonly Dictionary<uint, WeaponForm> weapons = [];
	readonly Dictionary<uint, SoundForm> sounds = [];

	// Forms of sounds by editor ID, some of which are known by that of an older kind of record.
	readonly Dictionary<string, uint> soundNames = new( StringComparer.OrdinalIgnoreCase );

	// The impact that each set has for each material, the sound of each impact, and what each material is like.
	readonly Dictionary<uint, Dictionary<uint, uint>> impactSets = [];
	readonly Dictionary<uint, uint> impacts = [];
	readonly Dictionary<uint, uint> materialParents = [];
	readonly Dictionary<string, uint> materials = new( StringComparer.OrdinalIgnoreCase );

	public IReadOnlyDictionary<uint, WeaponForm> Weapons => weapons;
	public IReadOnlyDictionary<uint, SoundForm> Sounds => sounds;

	/// <summary>
	/// Read everything about weapons.
	/// </summary>
	/// <param name="strings">Opens the strings of a plugin, or gives null if it has none.</param>
	public void ReadWeapons( Func<string, StringTable> strings )
	{
		foreach ( var plugin in Plugins )
		{
			var table = strings( plugin.Name );
			string Text( PluginField field ) => plugin.IsLocalized ? table?.Find( field.UInt32() ) ?? "" : field.String();
			void Each( string type, Action<PluginEntry, List<PluginField>> read )
			{
				foreach ( var record in TopGroup( plugin, type ) )
					read( record, plugin.ReadFields( record ) );
			}

			ReadRanged( plugin, Text, Each );
			Each( "WEAP", ( record, fields ) => weapons[record.FormId] = ReadWeapon( plugin, record, fields, Text ) );
			Each( "SNDR", ( record, fields ) => sounds[record.FormId] = ReadSound( fields ) );
			Each( "IPDS", ( record, fields ) =>
			{
				var set = impactSets[record.FormId] = [];
				foreach ( var field in fields.Where( x => x.Type == "PNAM" && x.Data.Length >= 8 ) )
					set[plugin.FormId( field )] = plugin.FormId( field with { Data = field.Data[4..] } );
			} );
			Each( "IPCT", ( record, fields ) =>
			{
				if ( fields.FirstOrDefault( x => x.Type == "SNAM" ) is { Type: not null } sound ) impacts[record.FormId] = plugin.FormId( sound );
			} );
			Each( "MATT", ( record, fields ) =>
			{
				if ( FieldString( fields, "EDID" ) is { } name ) materials[name] = record.FormId;
				if ( fields.FirstOrDefault( x => x.Type == "PNAM" ) is { Type: not null } parent ) materialParents[record.FormId] = plugin.FormId( parent );
			} );
		}
		ReadSoundNames();
	}

	void ReadSoundNames()
	{
		foreach ( var (formId, sound) in sounds )
			soundNames[sound.EditorId] = formId;

		foreach ( var plugin in Plugins )
		{
			foreach ( var record in TopGroup( plugin, "SOUN" ) )
			{
				var fields = plugin.ReadFields( record );
				if ( FieldString( fields, "EDID" ) is { } name && fields.FirstOrDefault( x => x.Type == "SDSC" ) is { Type: not null } sound && plugin.FormId( sound ) is not 0 and var form )
					soundNames[name] = form;
			}
		}
	}

	static WeaponForm ReadWeapon( Plugin plugin, PluginEntry record, List<PluginField> fields, Func<PluginField, string> text )
	{
		var weapon = new WeaponForm { FormId = record.FormId, IsPlayable = ((uint)record.Flags & NonPlayableRecord) == 0 };
		foreach ( var field in fields )
		{
			switch ( field.Type )
			{
				case "EDID":
					weapon.EditorId = field.String();
					break;
				case "FULL":
					weapon.Name = text( field ).Trim();
					break;
				case "MODL":
					weapon.Model = field.MeshPath();
					break;
				case "WNAM":
					weapon.FirstPersonModel = plugin.FormId( field );
					break;
				case "CNAM":
					weapon.Template = plugin.FormId( field );
					break;
				case "EITM":
					weapon.Enchantment = plugin.FormId( field );
					break;
				case "SNAM":
					weapon.AttackSound = plugin.FormId( field );
					break;
				case "TNAM":
					weapon.SwingSound = plugin.FormId( field );
					break;
				case "NAM9":
					weapon.DrawSound = plugin.FormId( field );
					break;
				case "NAM8":
					weapon.SheatheSound = plugin.FormId( field );
					break;
				case "INAM":
					weapon.Impacts = plugin.FormId( field );
					break;
				case "DATA" when field.Data.Length >= 10:
					(weapon.Value, weapon.Damage) = (field.Int32(), field.UInt16( 8 ));
					break;
				case "DNAM" when field.Data.Length >= 14:
					weapon.Type = (SkyrimWeaponType)field.Byte();
					(weapon.Speed, weapon.Reach) = (field.Single( 4 ), field.Single( 8 ));
					int flags = field.UInt16( 12 );
					weapon.CanDrop = (flags & CannotDrop) == 0;
					weapon.IsPlayable &= (flags & NonPlayable) == 0;
					if ( field.Data.Length >= 36 ) weapon.Range = field.Single( 32 );
					break;
			}
		}
		return weapon;
	}

	static SoundForm ReadSound( List<PluginField> fields )
	{
		const float Hundredth = 0.01f;

		var files = fields.Where( x => x.Type == "ANAM" ).Select( x => SoundPath( x.String() ) ).ToArray();
		float volume = 1, volumeVariance = 0, pitch = 1, pitchVariance = 0;
		if ( fields.FirstOrDefault( x => x.Type == "BNAM" ) is { Type: not null, Data.Length: >= 6 } data )
		{
			pitch += (sbyte)data.Byte() * Hundredth;
			pitchVariance = (sbyte)data.Byte( 1 ) * Hundredth;
			volume = FromDecibels( data.UInt16( 4 ) * Hundredth );
			volumeVariance = volume - volume * FromDecibels( data.Byte( 3 ) );
		}
		return new SoundForm( FieldString( fields, "EDID" ) ?? "", files, volume, volumeVariance, pitch, pitchVariance );
	}

	/// <summary>How loud something is that's quieter by some decibels.</summary>
	static float FromDecibels( float quieter ) => MathF.Pow( 10, -quieter / 20 );

	static string SoundPath( string path )
	{
		path = path.Replace( '\\', '/' ).TrimStart( '/' ).ToLowerInvariant();
		if ( path.StartsWith( "data/" ) ) path = path[5..];
		return path.StartsWith( "sound/" ) ? path : $"sound/{path}";
	}

	/// <summary>
	/// The sound of something that hits a material, or zero.
	/// </summary>
	/// <param name="impactSet">The form of what it sounds like on each.</param>
	/// <param name="material">The name of the material.</param>
	public uint ImpactSound( uint impactSet, string material )
	{
		if ( !impactSets.TryGetValue( impactSet, out var set ) )
			return 0;

		// Materials that aren't in the set are like others.
		uint current = materials.GetValueOrDefault( material );
		for ( int depth = 0; current != 0 && depth < MaxTemplateDepth; depth++ )
		{
			if ( set.TryGetValue( current, out uint impact ) )
				return impacts.GetValueOrDefault( impact );
			current = materialParents.GetValueOrDefault( current );
		}
		return 0;
	}
}
