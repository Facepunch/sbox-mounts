namespace CreationEngine.Formats;

/// <summary>
/// A kind of actor.
/// </summary>
public sealed class RaceForm
{
	public uint FormId;
	public string EditorId = "";

	/// <summary>What it looks like with nothing on.</summary>
	public uint Skin;

	/// <summary>The race whose armor fits it, if it's not its own.</summary>
	public uint ArmorRace;

	/// <summary>Normalized paths of the skeletons for males and females.</summary>
	public string[] Skeletons = [null, null];

	public float[] Heights = [1, 1];
	public float Health = 50, UnarmedDamage = 4, UnarmedReach = 64;
	public uint WalkMovement, RunMovement;
	public bool IsChild, IsImmobile;
}

/// <summary>
/// Something that can be worn.
/// </summary>
public sealed record ArmorForm( uint Slots, uint[] Addons );

/// <summary>
/// What an armor looks like on some races.
/// </summary>
/// <param name="Races">The races it fits.</param>
/// <param name="Slots">The body parts it covers.</param>
/// <param name="Priorities">Which of those that cover the same body part is seen, for males and females.</param>
/// <param name="Models">Normalized paths for males and females, or null.</param>
/// <param name="Skins">Texture sets for males and females that replace the models' own, or zero.</param>
public sealed record ArmorAddonForm( uint[] Races, uint Slots, int[] Priorities, string[] Models, uint[] Skins );

/// <summary>
/// An actor, with whatever it gets from its templates.
/// </summary>
public sealed class ActorForm
{
	public uint FormId;
	public string EditorId = "", Name = "";
	public bool IsFemale, IsUnique;
	public uint Race, Skin, Outfit, Template, CombatStyle;
	public ActorTemplates TemplateFlags;
	public float Height = 1, Weight;
	public int Level = 1, HealthOffset;

	/// <summary>How much health the editor has it have, which is nothing for those who are there as corpses.</summary>
	public int StoredHealth;
	public int Aggression, Confidence;

	/// <summary>How close anyone it has nothing against can get before it attacks.</summary>
	public uint AttackDistance;
	public uint[] Factions = [];

	/// <summary>What it carries, which may be leveled lists.</summary>
	public uint[] Items = [];

	public Color SkinTint = Color.White;
	public bool HasSkinTint;

	/// <summary>The actor whose face it has.</summary>
	public uint Face;
}

[Flags]
public enum ActorTemplates
{
	Traits = 1 << 0,
	Stats = 1 << 1,
	Factions = 1 << 2,
	AiData = 1 << 4,
	BaseData = 1 << 7,
	Inventory = 1 << 8,
}

public sealed partial class SkyrimPlugins
{
	const uint FemaleFlag = 1, UniqueFlag = 1 << 5, PlayerLevelFlag = 1 << 7;
	const uint ChildRace = 1 << 2, ImmobileRace = 1 << 9;
	const int UseAllFlag = 1 << 2;
	const int MaxTemplateDepth = 8;

	readonly Dictionary<uint, RaceForm> races = [];
	readonly Dictionary<uint, ArmorForm> armors = [];
	readonly Dictionary<uint, ArmorAddonForm> armorAddons = [];
	readonly Dictionary<uint, uint[]> outfits = [];
	readonly Dictionary<uint, uint[]> leveledLists = [];

	/// <summary>Leveled lists that give everything that's in them.</summary>
	readonly HashSet<uint> sets = [];
	readonly Dictionary<uint, string[]> textureSets = [];
	readonly Dictionary<uint, ActorForm> actors = [];
	readonly Dictionary<uint, (float Walk, float Run)> movements = [];
	readonly Dictionary<string, uint> movementNames = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<uint, List<(uint Other, uint Reaction)>> factions = [];
	uint playerFaction;

	public IReadOnlyDictionary<uint, RaceForm> Races => races;
	public IReadOnlyDictionary<uint, ArmorForm> Armors => armors;
	public IReadOnlyDictionary<uint, ArmorAddonForm> ArmorAddons => armorAddons;

	/// <summary>What's read of texture sets.</summary>
	static readonly string[] textureSetFields = ["TX00", "TX01", "TX03", "TX04", "TX07"];

	/// <summary>The color, normal, glow, detail and specular textures of texture sets, as materials have them.</summary>
	public IReadOnlyDictionary<uint, string[]> TextureSets => textureSets;

	/// <summary>Actors by form ID, before their templates are applied.</summary>
	public IReadOnlyDictionary<uint, ActorForm> Actors => actors;

	/// <summary>
	/// Read everything about actors.
	/// </summary>
	/// <param name="strings">Opens the strings of a plugin, or gives null if it has none.</param>
	public void ReadActors( Func<string, StringTable> strings )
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

			Each( "RACE", ( record, fields ) => races[record.FormId] = ReadRace( plugin, record.FormId, fields ) );
			Each( "ARMO", ( record, fields ) => armors[record.FormId] = new ArmorForm(
				fields.FirstOrDefault( x => x.Type is "BOD2" or "BODT" ) is { Type: not null } slots ? slots.UInt32() : 0,
				fields.Where( x => x.Type == "MODL" && x.Data.Length == 4 ).Select( plugin.FormId ).ToArray() ) );
			Each( "ARMA", ( record, fields ) => armorAddons[record.FormId] = ReadArmorAddon( plugin, fields ) );
			Each( "OTFT", ( record, fields ) => outfits[record.FormId] = fields.Where( x => x.Type == "INAM" )
				.SelectMany( x => Enumerable.Range( 0, x.Data.Length / 4 ).Select( i => plugin.FormId( x with { Data = x.Data[(i * 4)..] } ) ) ).ToArray() );
			foreach ( var type in new[] { "LVLI", "LVLN" } )
			{
				Each( type, ( record, fields ) =>
				{
					leveledLists[record.FormId] = fields.Where( x => x.Type == "LVLO" ).Select( x => plugin.FormId( x with { Data = x.Data[4..] } ) ).ToArray();
					sets.Remove( record.FormId );
					if ( fields.Any( x => x.Type == "LVLF" && (x.Byte() & UseAllFlag) != 0 ) ) sets.Add( record.FormId );
				} );
			}
			Each( "TXST", ( record, fields ) => textureSets[record.FormId] = [.. textureSetFields.Select( x => FieldString( fields, x ) )] );
			Each( "MOVT", ( record, fields ) =>
			{
				var speed = fields.FirstOrDefault( x => x.Type == "SPED" );
				if ( speed.Data.Length < 24 ) return;
				movements[record.FormId] = (speed.Single( 16 ), speed.Single( 20 ));
				if ( FieldString( fields, "MNAM" ) is { Length: > 0 } name ) movementNames[name] = record.FormId;
			} );
			Each( "FACT", ( record, fields ) =>
			{
				if ( FieldString( fields, "EDID" ) == "PlayerFaction" ) playerFaction = record.FormId;
				factions[record.FormId] = fields.Where( x => x.Type == "XNAM" && x.Data.Length >= 12 ).Select( x => (plugin.FormId( x ), x.UInt32( 8 )) ).ToList();
			} );
			Each( "NPC_", ( record, fields ) => actors[record.FormId] = ReadActor( plugin, record.FormId, fields, Text ) );
		}
	}

	static RaceForm ReadRace( Plugin plugin, uint formId, List<PluginField> fields )
	{
		var race = new RaceForm { FormId = formId };
		int sex = 0;
		foreach ( var field in fields )
		{
			switch ( field.Type )
			{
				case "EDID":
					race.EditorId = field.String();
					break;
				case "WNAM":
					race.Skin = plugin.FormId( field );
					break;
				case "RNAM":
					race.ArmorRace = plugin.FormId( field );
					break;
				case "WKMV":
					race.WalkMovement = plugin.FormId( field );
					break;
				case "RNMV":
					race.RunMovement = plugin.FormId( field );
					break;
				case "ANAM" when sex < 2:
					race.Skeletons[sex++] = field.MeshPath();
					break;
				case "DATA" when field.Data.Length >= 104:
					race.Heights = [field.Single( 16 ), field.Single( 20 )];
					uint flags = field.UInt32( 32 );
					race.IsChild = (flags & ChildRace) != 0;
					race.IsImmobile = (flags & ImmobileRace) != 0;
					race.Health = field.Single( 36 );
					race.UnarmedDamage = field.Single( 96 );
					race.UnarmedReach = field.Single( 100 );
					break;
			}
		}
		race.Skeletons[1] ??= race.Skeletons[0];
		return race;
	}

	static ArmorAddonForm ReadArmorAddon( Plugin plugin, List<PluginField> fields )
	{
		var fits = new List<uint>();
		uint slots = 0;
		int[] priorities = [0, 0];
		string[] models = [null, null];
		uint[] skins = [0, 0];
		foreach ( var field in fields )
		{
			switch ( field.Type )
			{
				case "RNAM" or "MODL":
					fits.Add( plugin.FormId( field ) );
					break;
				case "BOD2" or "BODT":
					slots = field.UInt32();
					break;
				case "DNAM" when field.Data.Length >= 2:
					priorities = [field.Data.Span[0], field.Data.Span[1]];
					break;
				case "MOD2" or "MOD3":
					models[field.Type[3] - '2'] = field.MeshPath();
					break;
				case "NAM0" or "NAM1":
					skins[field.Type[3] - '0'] = plugin.FormId( field );
					break;
			}
		}
		models[0] ??= models[1];
		models[1] ??= models[0];
		return new ArmorAddonForm( fits.ToArray(), slots, priorities, models, skins );
	}

	static ActorForm ReadActor( Plugin plugin, uint formId, List<PluginField> fields, Func<PluginField, string> text )
	{
		var actor = new ActorForm { FormId = formId, Face = formId };
		var factions = new List<uint>();
		var items = new List<uint>();
		foreach ( var field in fields )
		{
			switch ( field.Type )
			{
				case "EDID":
					actor.EditorId = field.String();
					break;
				case "FULL":
					actor.Name = text( field );
					break;
				case "ACBS":
					uint flags = field.UInt32();
					actor.IsFemale = (flags & FemaleFlag) != 0;
					actor.IsUnique = (flags & UniqueFlag) != 0;
					// Some follow the player's level, between limits.
					actor.Level = field.UInt16( (flags & PlayerLevelFlag) != 0 ? 10 : 8 );
					actor.TemplateFlags = (ActorTemplates)field.UInt16( 18 );
					actor.HealthOffset = (short)field.UInt16( 20 );
					break;
				case "DNAM" when field.Data.Length >= 38:
					actor.StoredHealth = (short)field.UInt16( 36 );
					break;
				case "TPLT":
					actor.Template = plugin.FormId( field );
					break;
				case "RNAM":
					actor.Race = plugin.FormId( field );
					break;
				case "WNAM":
					actor.Skin = plugin.FormId( field );
					break;
				case "DOFT":
					actor.Outfit = plugin.FormId( field );
					break;
				case "ZNAM":
					actor.CombatStyle = plugin.FormId( field );
					break;
				case "SNAM":
					factions.Add( plugin.FormId( field ) );
					break;
				case "CNTO":
					items.Add( plugin.FormId( field ) );
					break;
				case "AIDT":
					(actor.Aggression, actor.Confidence) = (field.Byte(), field.Byte( 1 ));
					if ( field.Data.Length >= 20 && field.Byte( 6 ) != 0 ) actor.AttackDistance = field.UInt32( 16 );
					break;
				case "NAM6":
					actor.Height = field.Single();
					break;
				case "NAM7":
					actor.Weight = field.Single();
					break;
				case "QNAM":
					(actor.SkinTint, actor.HasSkinTint) = (new Color( field.Single(), field.Single( 4 ), field.Single( 8 ) ), true);
					break;
			}
		}
		actor.Factions = factions.ToArray();
		actor.Items = items.ToArray();
		return actor;
	}

	/// <summary>
	/// The actor that an actor or a leveled list of them stands for, with its templates applied. Null if there's none.
	/// </summary>
	public ActorForm ResolveActor( uint formId, int depth = 0 )
	{
		if ( depth > MaxTemplateDepth )
			return null;
		if ( leveledLists.TryGetValue( formId, out var list ) )
			return list.Select( x => ResolveActor( x, depth + 1 ) ).FirstOrDefault( x => x is not null );
		if ( !actors.TryGetValue( formId, out var actor ) )
			return null;
		if ( actor.TemplateFlags == 0 || ResolveActor( actor.Template, depth + 1 ) is not { } template )
			return actor;

		bool From( ActorTemplates part ) => (actor.TemplateFlags & part) != 0;
		var (traits, stats, data) = (From( ActorTemplates.Traits ) ? template : actor, From( ActorTemplates.Stats ) ? template : actor, From( ActorTemplates.BaseData ) ? template : actor);
		return new ActorForm
		{
			FormId = actor.FormId,
			EditorId = actor.EditorId,
			IsUnique = actor.IsUnique,
			Template = actor.Template,
			Name = data.Name,
			IsFemale = traits.IsFemale,
			Race = traits.Race,
			Skin = traits.Skin,
			Height = traits.Height,
			Weight = traits.Weight,
			SkinTint = traits.SkinTint,
			HasSkinTint = traits.HasSkinTint,
			Face = traits.Face,
			Level = stats.Level,
			HealthOffset = stats.HealthOffset,
			StoredHealth = stats.StoredHealth,
			Outfit = (From( ActorTemplates.Inventory ) ? template : actor).Outfit,
			Items = (From( ActorTemplates.Inventory ) ? template : actor).Items,
			Factions = (From( ActorTemplates.Factions ) ? template : actor).Factions,
			Aggression = (From( ActorTemplates.AiData ) ? template : actor).Aggression,
			Confidence = (From( ActorTemplates.AiData ) ? template : actor).Confidence,
			AttackDistance = (From( ActorTemplates.AiData ) ? template : actor).AttackDistance,
			CombatStyle = (From( ActorTemplates.AiData ) ? template : actor).CombatStyle,
		};
	}

	/// <summary>
	/// What an actor's outfit comes to, taking the first of anything it leaves to chance.
	/// </summary>
	public IEnumerable<ArmorForm> ReadOutfit( uint formId )
	{
		return outfits.TryGetValue( formId, out var items ) ? items.SelectMany( x => Find( x, 0 ) ) : [];

		ArmorForm[] Find( uint item, int depth )
		{
			if ( armors.TryGetValue( item, out var armor ) ) return [armor];
			if ( depth > MaxTemplateDepth || !leveledLists.TryGetValue( item, out var list ) ) return [];
			var found = list.Select( x => Find( x, depth + 1 ) );
			return sets.Contains( item ) ? found.SelectMany( x => x ).ToArray() : found.FirstOrDefault( x => x.Length > 0 ) ?? [];
		}
	}

	/// <summary>
	/// Whether an actor goes for the player on sight.
	/// </summary>
	public bool IsHostile( ActorForm actor )
	{
		const int Aggressive = 1, VeryAggressive = 2, Frenzied = 3;
		const uint Enemy = 1, Ally = 2, Friend = 3;

		var reactions = actor.Factions.SelectMany( x => Reactions( x, playerFaction ).Concat( Reactions( playerFaction, x ) ) ).ToHashSet();
		bool friendly = reactions.Contains( Ally ) || reactions.Contains( Friend );
		return actor.Aggression switch
		{
			Aggressive => reactions.Contains( Enemy ),
			VeryAggressive => !friendly,
			>= Frenzied => true,
			// Predators aren't aggressive, but won't put up with anyone near them.
			_ => actor.AttackDistance > 0 && actor.Confidence > 0 && !friendly,
		};

		IEnumerable<uint> Reactions( uint from, uint to ) =>
			factions.TryGetValue( from, out var relations ) ? relations.Where( x => x.Other == to ).Select( x => x.Reaction ) : [];
	}

	/// <summary>
	/// How much health an actor has. Corpses have none.
	/// </summary>
	/// <param name="actor">The actor.</param>
	/// <param name="race">What it is.</param>
	public static float HealthOf( ActorForm actor, RaceForm race )
	{
		const float HealthPerLevel = 5;

		// Some that are alive are left with nothing by this, as it's only about right.
		float health = race.Health + actor.HealthOffset + Math.Max( actor.Level - 1, 0 ) * HealthPerLevel;
		return health >= 1 ? health : actor.StoredHealth;
	}

	/// <summary>How fast a race walks and runs.</summary>
	public (float Walk, float Run) ReadSpeeds( RaceForm race )
	{
		// Behaviors name the rest, mostly after the folder of the skeleton.
		var folders = race.Skeletons[0]?.Split( '/' ) ?? [];
		var name = folders.Length < 4 ? "" : folders[2] switch { "character" => "NPC", "canine" => folders[3].Split( ' ' )[^1], var folder => folder };
		uint Named( string suffix ) => movementNames.GetValueOrDefault( name + suffix );

		uint fallback = Named( "Default" );
		float walk = movements.TryGetValue( race.WalkMovement != 0 ? race.WalkMovement : fallback, out var walking ) ? walking.Walk : 0;
		uint runMovement = race.RunMovement != 0 ? race.RunMovement : Named( "CombatRun" ) is var combat and not 0 ? combat : fallback;
		float run = movements.TryGetValue( runMovement, out var running ) ? running.Run : 0;
		if ( walk <= 0 ) walk = 80;
		return (walk, run > walk ? run : walk * 2);
	}

	/// <summary>
	/// Normalized path of the head that was made for an actor.
	/// </summary>
	public string FacePath( ActorForm actor )
	{
		var (plugin, id) = OwnerOf( actor.Face );
		return $"meshes/actors/character/facegendata/facegeom/{plugin.Name.ToLowerInvariant()}/{id:x8}.nif";
	}
}
