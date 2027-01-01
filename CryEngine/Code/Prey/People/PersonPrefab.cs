using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Mounting;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace Prey;

/// <summary>Someone of the crew to spawn. Who it is may be left open until then, and their model comes in once they're there.</summary>
internal sealed class PersonPrefab : ResourceLoader<PreyGameMount>
{
	readonly PersonRole role;

	public PersonPrefab( PersonRole role )
	{
		this.role = role;
		// The sandbox's spawn menu sorts a mount's prefabs by tag
		Tags.Add( "npc" );
	}

	protected override object Load()
	{
		// It has to be there before this one can point to it
		var gun = role.Armed ? GameObject.GetPrefab( Host.PrefabUri( "weapons/pistol" ) ) : null;
		var one = role.Of( Host.People ) is { Length: > 0 } able ? able[able.Length / 2] : null;
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", role.Title ).WithMetadata( "Group", "Crew of Talos I" );
		if ( one is not null )
			builder.WithMetadata( "PreviewModel", Host.ModelUri( one ) );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			// Other mods' scene systems may have put something of their own in here first, which would become the prefab
			foreach ( var stray in Game.ActiveScene.Children.ToArray() )
				stray.DestroyImmediate();
			Create( role, one, gun );
		}
		return builder.Create();
	}

	/// <summary>Puts one together in the active scene.</summary>
	static void Create( PersonRole role, PersonKind like, GameObject gun )
	{
		const float metre = Space.Metre;
		float radius = (like?.Radius ?? 0.32f) * metre, height = (like?.Height ?? 1.8f) * metre;
		// Off until it's all there: some parts look for others as they come on
		var root = new GameObject( false, role.Title ) { NetworkMode = NetworkMode.Object };
		root.Tags.Add( "npc", "removable" );
		var renderer = new GameObject( root, true, "Model" ).AddComponent<SkinnedModelRenderer>();
		renderer.UseAnimGraph = true;

		var capsule = root.AddComponent<CapsuleCollider>();
		capsule.Radius = radius;
		capsule.Start = Vector3.Up * radius;
		capsule.End = Vector3.Up * (height - radius);
		var body = root.AddComponent<Rigidbody>();
		body.MassOverride = like?.Mass ?? 80;
		body.AngularDamping = 2;
		body.Locking = new PhysicsLock { Pitch = true, Roll = true };

		var agent = root.AddComponent<NavMeshAgent>();
		agent.Radius = radius;
		agent.Height = height;
		var walking = root.AddComponent<NavigationLayer>();
		walking.WalkSpeed = (like?.WalkSpeed ?? 1.4f) * metre;
		walking.RunSpeed = (like?.RunSpeed ?? 4.2f) * metre;
		walking.TurnSpeed = 5;
		var senses = root.AddComponent<SensesLayer>();
		senses.SightRange = 2000;
		senses.HearingRange = 900;
		root.AddComponent<AnimationLayer>().EnableFootstepSounds = false;

		var npc = root.AddComponent<Person>();
		npc.RoleId = role.Id;
		npc.Renderer = renderer;
		npc.DisplayName = role.Title;
		npc.Faction = role.Controlled ? Factions.Monster : role.Foe ? Factions.Enemy : role.Armed ? Factions.Ally : Factions.Citizen;
		npc.MaxHealth = npc.Health = like?.Health ?? 30;
		npc.EyeHeight = height * 0.92f;
		if ( gun.IsValid() )
			npc.WeaponChoices = new List<GameObject> { gun };
		root.Enabled = true;
	}
}
