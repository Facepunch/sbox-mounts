using Sandbox.Npcs.Layers;

namespace IdTech3;

sealed class SoldierPrefab( GameData game, string character, string team, string role ) : ResourceLoader<IdTech3Mount>
{
	PrefabFile prefab;

	protected override async Task<object> LoadAsync()
	{
		var path = game.FileResourcePath( character, ".vmdl" );
		var model = await Host.GetByPath( path ).GetOrCreate() as Model;
		if ( model is null || model.IsError ) return null;
		var label = role switch { "cvops" => "Covert Ops", "fieldops" => "Field Ops", _ => role.ToTitleCase() };
		var title = $"{team.ToTitleCase()} {label}";
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title )
			.WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			go.Tags.Add( "npc" );
			var visual = new GameObject( go, true, "Model" ) { LocalPosition = Vector3.Up * -model.Bounds.Mins.z };
			var renderer = visual.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.UseAnimGraph = true;

			var hull = new GameObject( go, true, "Collider" );
			hull.Tags.Add( "playercontroller" );
			var capsule = hull.AddComponent<CapsuleCollider>();
			capsule.Radius = 16;
			capsule.Start = Vector3.Up * 16;
			capsule.End = Vector3.Up * 48;
			var body = go.AddComponent<Rigidbody>();
			body.MotionEnabled = false;
			body.EnableImpactDamage = false;
			body.CollisionEventsEnabled = true;
			body.Locking = new PhysicsLock { Pitch = true, Roll = true };
			var agent = go.AddComponent<NavMeshAgent>();
			agent.Radius = 16;
			agent.Height = 64;
			var navigation = go.AddComponent<NavigationLayer>();
			navigation.MovementMode = NavigationLayer.MovementModes.Kinematic;
			navigation.WalkSpeed = 100;
			navigation.RunSpeed = 240;
			go.AddComponent<SensesLayer>();
			var animation = go.AddComponent<AnimationLayer>();
			animation.EnableFootstepSounds = false;
			var npc = go.AddComponent<Soldier>();
			npc.DisplayName = title;
			npc.Faction = $"wolfet_{team}";
			npc.Renderer = renderer;
			npc.Animation = animation;
			npc.EyeHeight = 56;
			npc.AnimationGraph = game.ResourcePath( SoldierGraph.ResourceName, ".ag" );
		}
		return prefab = builder.Create();
	}

	protected override void Shutdown() => PrefabBuilder.Destroy( prefab );
}
