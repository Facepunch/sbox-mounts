using Sandbox.Npcs.Layers;

namespace IdTech3.jedi;

/// <summary>Builds native NPC prefabs without a game-specific spawning interface.</summary>
public static class JediNpcPrefabs
{
	public static PrefabFile BuildPrefab( JediNpcTemplate template, JediBotProfile profile, string path, bool fixedLoadout = false, string weaponPath = null, string group = "Jedi Academy" )
	{
		var builder = new PrefabBuilder().WithName( path ).WithMetadata( "Title", template.Name )
			.WithMetadata( "Group", group ).WithMetadata( "Category", $"Npc/Humanoid/{group}" )
			.WithMetadata( "PreviewModel", profile.ModelPath );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( false, template.Name );
			root.NetworkMode = NetworkMode.Object;
			root.Tags.Add( "npc", "removable", "jedi_npc" );
			// Keep the visible feet slightly above the grounded collision hull in every spawn path.
			var character = new GameObject( root, true, "Character" ) { LocalPosition = Vector3.Up * JediNpc.VisualGroundClearance };
			var renderer = character.AddComponent<SkinnedModelRenderer>();
			renderer.Model = Model.Load( profile.ModelPath );
			renderer.UseAnimGraph = false;
			var box = root.AddComponent<BoxCollider>();
			box.Center = new Vector3( 0, 0, 32 );
			box.Scale = new Vector3( 30, 30, 64 );
			// BaseNpc hands this body to the standard physgun while carried, then back to navigation.
			var body = root.AddComponent<Rigidbody>();
			body.MassOverride = 80;
			var agent = root.AddComponent<NavMeshAgent>();
			agent.Height = 64;
			agent.Radius = 15;
			agent.MaxSpeed = 250;
			agent.UpdateRotation = false;
			root.AddComponent<NavigationLayer>();
			var npc = root.AddComponent<JediNpc>();
			npc.Renderer = renderer;
			npc.Configure( template, profile );
			if ( fixedLoadout )
			{
				npc.FixedWeaponPath = weaponPath ?? "mount://jediacademy/" + JediWeapons.Get( template.Weapon ).PrefabPath;
				npc.WeaponChoices = [];
			}
			root.AddComponent<JediNpcAnimator>().Npc = npc;
			root.Enabled = true;
		}
		return builder.Create();
	}
}
