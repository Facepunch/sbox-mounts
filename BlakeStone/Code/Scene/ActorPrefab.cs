using Sandbox;
using Sandbox.Mounting;

namespace BlakeStone;

internal sealed class ActorPrefab( string kind, string title, int page ) : ResourceLoader<BlakeStoneMount>
{
	PrefabFile prefab;

	internal static void Register( MountContext context )
	{
		static void Actor( MountContext context, string name, string label, int icon )
		{
			context.Add( ResourceType.GameResource, $"catalogue/{icon}.sprite", new CatalogueSprite( icon ) );
			var loader = new ActorPrefab( name, label, icon );
			loader.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, $"npcs/{name}", loader );
		}

		// wolf3d_npc_spawnmenu NPC_TYPES and cl_wolf3d_spawnicons, AoG full.
		Actor( context, "scientist", "Biotech (General Scientist)", 259 );
		Actor( context, "rentacop", "Rent-A-Cop", 106 );
		Actor( context, "proguard", "Pro Guard", 155 );
		Actor( context, "swat", "SWAT Guard", 205 );
		Actor( context, "geneticguard", "Genetic Guard", 505 );
		Actor( context, "mutanthuman1", "Experimental Mech-Sentinel", 521 );
		Actor( context, "mutanthuman2", "Mutant Human Type 2", 537 );
		Actor( context, "pod", "Pod Alien", 465 );
		Actor( context, "electroalien", "High Energy Plasma Alien", 481 );
		Actor( context, "floatingbomb", "Perscan Drone", 401 );
		Actor( context, "liquid", "Fluid Alien", 619 );
		Actor( context, "spidermutant", "Spider Mutant", 724 );
		Actor( context, "breatherbeast", "Breather Beast", 743 );
		Actor( context, "cyborgwarrior", "Cyborg Warrior", 756 );
		Actor( context, "reptilianwarrior", "Reptilian Warrior", 769 );
		Actor( context, "aciddragon", "Acid Dragon", 782 );
		Actor( context, "mechguardian", "Mech Guardian", 801 );
		Actor( context, "gurney", "Mutated Guard", 600 );
		Actor( context, "hangterrot", "Automated Heavy Armored Robot Turret", 653 );
		Actor( context, "goldstern", "Dr. Goldfire", 309 );
	}

	protected override object Load()
	{
		if ( IsShutdown || Host?.Pictures == null ) return null;
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, title );
			ItemPrefab.Preview( go, Host, page, true );
			var actor = BlakeWorld.BuildActor( go, kind );
			actor.Cell = actor.Parameter = actor.Contents = -1;
			builder.WithMetadata( "Title", title );
		}
		return prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		if ( prefab != null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
		base.Shutdown();
	}
}
