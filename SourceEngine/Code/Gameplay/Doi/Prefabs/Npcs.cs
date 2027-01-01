using Sandbox.Npcs.Layers;

namespace Source1.Doi.Prefabs;

[Library]
public static class Npcs
{
	/// <summary>A side's soldiers. The body of each role is a numbered player model, and every body wears the side's helmet.</summary>
	readonly record struct Side( string Name, string Title, string Folder, string Helmet, bool Friendly,
		(string Role, string Title, int Body, string Weapon, string Voice)[] Roles );

	static readonly Side[] Sides =
	[
		new( "american", "American", "american", "american_helmet", true,
		[
			("rifleman", "Rifleman", 6, "m1garand", "American01"),
			("assault", "Assault", 1, "thompson_m1a1", "American02"),
			("support", "Support", 4, "bar", "AfricanAmerican"),
			("sniper", "Sniper", 3, "springfield", "American01"),
			("machinegunner", "Machine Gunner", 5, "m1919", "American02"),
			("rocket", "Rocket Infantry", 9, "bazooka", "AfricanAmerican"),
		] ),
		new( "british", "British", "british", "british_helmet", true,
		[
			("rifleman", "Rifleman", 5, "enfield", "English"),
			("assault", "Assault", 4, "sten_mk2", "Scottish"),
			("support", "Support", 7, "bren_mk2", "Canadian"),
			("sniper", "Sniper", 1, "enfield", "Australian"),
			("machinegunner", "Machine Gunner", 9, "lewis", "Indian"),
			("rocket", "Rocket Infantry", 3, "piat", "English"),
		] ),
		new( "german", "German", "german", "german_helmet", false,
		[
			("rifleman", "Rifleman", 1, "k98", "German01"),
			("assault", "Assault", 2, "mp40", "German02"),
			("support", "Support", 3, "stg44", "German01"),
			("sniper", "Sniper", 8, "g43", "German02"),
			("machinegunner", "Machine Gunner", 4, "mg42", "German01"),
			("rocket", "Rocket Infantry", 5, "panzerschreck", "German02"),
		] ),
	];

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All() =>
		Sides.SelectMany( side => side.Roles.Select( role => SoldierClass( side, role.Role, role.Title, role.Body, role.Weapon, role.Voice ) ) );

	static EntityDefinition SoldierClass( Side side, string role, string title, int body, string weapon, string voice ) =>
		new( "doi", EntityKind.Npc, $"{side.Name}_{role}", $"{side.Title} {title}", $"models/characters/{side.Folder}/player_{side.Name}_{body:00}.mdl", "idle" )
		{
			RequiredPrefabs = [$"entities/weapons/{weapon}.prefab"],
			Build = p =>
			{
				p.Root.AddComponent<SoldierAnimator>();
				var npc = p.Npc<Soldier>();
				npc.Friendly = side.Friendly;
				npc.Voice = voice;
				npc.PatrolRadius = 2048;
				npc.SearchTimeout = 20;
				p.Root.GetComponent<SensesLayer>( true ).SightRange = 8192;
				p.Navigation( radius: 16, run: 220, walk: 100, opensDoors: true );
				p.Box( 32, 72 );
				var renderer = npc.Renderer;
				Attach( p, renderer, $"models/characters/{side.Folder}/{side.Helmet}.mdl" );
				npc.Weapon = p.Equip( weapon );
			}
		};

	/// <summary>Dresses the soldier in a model on its skeleton, such as a helmet.</summary>
	static void Attach( EntityPrefab p, SkinnedModelRenderer body, string model )
	{
		p.AddModel( new GameObject( body.GameObject, true, System.IO.Path.GetFileNameWithoutExtension( model ) ) );
		p.Model.ModelPath = model;
		p.Renderer.BoneMergeTarget = body;
		// MountedModel enables the attachment once its mesh is ready.
		p.Renderer.Enabled = false;
	}
}
