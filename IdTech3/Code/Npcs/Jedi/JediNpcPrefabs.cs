using Sandbox.Npcs.Layers;

namespace IdTech3.jedi;

/// <summary>Builds native NPC prefabs without a game-specific spawning interface.</summary>
public static class JediNpcPrefabs
{
	public static PrefabFile BuildPrefab( JediNpcTemplate template, JediBotProfile profile, string path, bool fixedLoadout = false, string weaponPath = null, string group = "Jedi Academy" ) =>
		BuildPrefab( template, profile, path, fixedLoadout, weaponPath, group, null );

	internal static PrefabFile BuildPrefab( JediNpcTemplate template, JediBotProfile profile, string path, bool fixedLoadout, string weaponPath, string group, JediNpcPreset preset )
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
			float scale = profile.Model == "ugnaught" || (profile.ModelMount == "jediacademy" && profile.Model == "jawa") ? .75f : 1f;
			// Keep the visible feet slightly above the grounded collision hull in every spawn path.
			var character = new GameObject( root, true, "Character" ) { LocalPosition = Vector3.Up * JediNpc.VisualGroundClearance, LocalScale = Vector3.One * scale };
			var renderer = character.AddComponent<SkinnedModelRenderer>();
			renderer.Model = Model.Load( profile.ModelPath );
			renderer.UseAnimGraph = false;
			var box = root.AddComponent<BoxCollider>();
			bool mouse = profile.Model == "mouse";
			var hull = mouse ? JediNpc.MouseHull : JediNpc.Hull;
			box.Center = hull.Center * scale;
			box.Scale = hull.Size * scale;
			if ( mouse && renderer.Model is { IsError: false } mouseModel )
				character.LocalPosition = Vector3.Up * (JediNpc.VisualGroundClearance - mouseModel.RenderBounds.Mins.z);
			// BaseNpc hands this body to the standard physgun while carried, then back to navigation.
			var body = root.AddComponent<Rigidbody>();
			body.MassOverride = 80;
			bool flies = profile.Model is "probe" or "interrogator" or "sentry" or "glider";
			if ( flies )
			{
				var flight = root.AddComponent<FlyingLayer>();
				flight.Bounds = FlyingLayer.FlyingBounds.AirOnly;
				flight.HoverHeight = 0;
				flight.Acceleration = 240;
				if ( renderer.Model is { IsError: false } model )
				{
					box.Center = model.RenderBounds.Center + character.LocalPosition;
					box.Scale = model.RenderBounds.Size;
				}
			}
			else
			{
				var agent = root.AddComponent<NavMeshAgent>();
				agent.Height = box.Scale.z;
				agent.Radius = box.Scale.x * .5f;
				agent.MaxSpeed = 250;
				agent.UpdateRotation = false;
				root.AddComponent<NavigationLayer>();
			}
			var npc = root.AddComponent<JediNpc>();
			npc.Renderer = renderer;
			npc.BodyScale = scale;
			npc.Configure( template, profile, giveWeapon: !fixedLoadout );
			if ( flies || mouse )
				npc.EyeHeight = box.Center.z;
			if ( fixedLoadout )
			{
				npc.FixedWeaponPath = preset is { Weapon: null } ? null
					: weaponPath ?? "mount://jediacademy/" + JediWeapons.Get( template.Weapon ).PrefabPath;
				npc.RandomSaber = preset?.RandomSaber == true;
				npc.InnateAttack = preset?.Attack ?? JediNpcAttack.None;
				npc.AttacksOtherSpecies = preset?.AttacksOtherSpecies == true;
				string carriedModel = preset?.Id switch
				{
					"tusken" or "tusken_free" => "tusken_staff",
					"tuskensniper" => "tusken_rifle",
					"noghri" or "noghri_free" => "noghri_stick",
					_ => null
				};
				if ( carriedModel != null )
				{
					var carried = new GameObject( root, true, "Weapon" );
					carried.AddComponent<ModelRenderer>().Model = Model.Load(
						$"mount://jediacademy/models/weapons2/{carriedModel}/{carriedModel}_w.glm.vmdl" );
					npc.CarriedAttackModel = carried;
				}
				npc.WeaponChoices = [];
			}
			root.AddComponent<JediNpcAnimator>().Npc = npc;
			root.Enabled = true;
		}
		return builder.Create();
	}
}
