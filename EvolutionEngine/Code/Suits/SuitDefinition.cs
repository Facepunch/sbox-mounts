namespace EvolutionEngine;

/// <param name="Name">The file name of the model.</param>
/// <param name="Folder">Where the game keeps the models, under the characters of the Tenno.</param>
/// <param name="Pieces">The models that it consists of, without their extension.</param>
internal sealed record SuitDefinition( string Name, string Title, string Folder, params string[] Pieces )
{
	public string ModelPath => $"models/player/{Name}.vmdl";

	public IEnumerable<string> Meshes => Pieces.Select( x => $"/Lotus/Characters/Tenno/{Folder}/{x}_skel.fbx" );
}

/// <summary>The Warframes as models for players. All of them have the same skeleton in the game.</summary>
internal static class WarframeSuits
{
	static readonly SuitDefinition[] All =
	[
		new( "excalibur", "Excalibur", "Excalibur", "ExcaliburBody", "ExcaliburHelmet" ),
		new( "excalibur_prime", "Excalibur Prime", "Excalibur", "ExcaliburPrimeBody", "ExcaliburPrimeHelmet" ),
		new( "volt", "Volt", "Volt", "VoltBody", "VoltHelmet" ),
		new( "mag", "Mag", "Mag", "MagBody", "MagHelmet" ),
		new( "rhino", "Rhino", "Rhino", "RhinoBody", "RhinoHelmet" ),
		new( "rhino_prime", "Rhino Prime", "Rhino", "RhinoPrimeBody", "RhinoPrimeHelmet" ),
		new( "loki", "Loki", "Loki", "LokiBody", "LokiHelmet" ),
		new( "loki_prime", "Loki Prime", "Loki", "LokiPrimeBody", "LokiPrimeHelmet" ),
		new( "ember", "Ember", "Ember", "EmberBody", "EmberHelmet" ),
		new( "ember_prime", "Ember Prime", "Ember", "EmberPrimeBody", "EmberPrimeHelmet" ),
		new( "frost", "Frost", "Frost", "FrostBody", "FrostBodyCoat", "FrostHelmet" ),
		new( "frost_prime", "Frost Prime", "Frost", "FrostPrimeBody", "FrostPrimeBodyCoat", "FrostPrimeHelmet" ),
		new( "ash", "Ash", "Ninja", "NinjaBody", "NinjaHelmet" ),
		new( "ash_prime", "Ash Prime", "Ninja", "AshPrimeBody", "AshPrimeHelmet" ),
		new( "nova", "Nova", "Antimatter", "AntimatterBody", "AntimatterHelmet" ),
		new( "nyx_prime", "Nyx Prime", "Excalibur", "NyxPrimeBody", "NyxPrimeHelmet" ),
		new( "saryn_prime", "Saryn Prime", "Medusa", "SarynPrimeBody", "SarynPrimeHelmet" ),
		new( "trinity", "Trinity", "Trinity", "TrinityBody", "TrinityHelmet" ),
		new( "valkyr_prime", "Valkyr Prime", "Berserker", "ValkyrPrimeBody", "ValkyrPrimeHelmet" ),
		new( "mesa_prime", "Mesa Prime", "Gunslinger", "MesaPrimeBody", "MesaPrimeHelmet" ),
		new( "wukong_prime", "Wukong Prime", "MonkeyKing", "WukongPrimeBody", "WukongPrimeHelmet" ),
		new( "nekros_prime", "Nekros Prime", "Necromancer", "NekrosPrimeBody", "NekrosPrimeHelmet" ),
		new( "wisp", "Wisp", "Wisp", "WispBody", "WispHelmet" ),
		new( "revenant", "Revenant", "Revenant", "RevenantBody", "RevenantHelmet" )
	];

	public static void Register( MountContext context, WarframeMount mount )
	{
		foreach ( var definition in All )
			if ( definition.Meshes.All( mount.ModelHeaders.Contains ) ) context.Add( ResourceType.Model, definition.ModelPath, new SuitModelLoader( definition ) );
	}
}
