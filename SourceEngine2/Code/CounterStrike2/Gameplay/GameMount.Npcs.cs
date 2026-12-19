using System;
using System.Linq;
using Sandbox;
using Sandbox.Mounting;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace SourceEngine2.CounterStrike2;

sealed partial class GameMount
{
	private string NpcClip( string weapon, string role )
	{
		var name = weapon switch
		{
			"ak47" => "ak",
			"m4a1" => "m4a4",
			"scar20" => "scar",
			"usp_silencer" => "usp",
			_ => weapon
		};

		return new[] { "rifle", "pistol" }
			.SelectMany( x => FilesUnder( $"animation/anims/world/{x}/{x}_{name}/", ".vnmclip_c" ) )
			.Select( x => (Path: x, File: System.IO.Path.GetFileName( x )) )
			.Where( x => x.File.StartsWith( $"{role}_", StringComparison.Ordinal ) && !x.File.Contains( "crouch" )
				&& !x.File.Contains( "empty" ) && !x.File.Contains( "silent" ) && !x.File.Contains( "last" )
				&& (role == "reload" || x.File.Contains( "+non_additive" )) )
			.OrderBy( x => x.File, StringComparer.Ordinal )
			.Select( x => Uri( System.IO.Path.ChangeExtension( x.Path, ".anim" ) ) )
			.FirstOrDefault();
	}

	private void AddAgents( MountContext context )
	{
		foreach ( var path in FilesUnder( "agents/models/", ".vmdl_c" ) )
		{
			var name = System.IO.Path.GetFileNameWithoutExtension( path );
			var terrorist = name.StartsWith( "tm_", StringComparison.Ordinal );
			if ( !terrorist && !name.StartsWith( "ctm_", StringComparison.Ordinal ) )
				continue;

			var title = $"CS2 {name[(name.IndexOf( '_' ) + 1)..].Replace( '_', ' ' ).ToUpperInvariant()} ({(terrorist ? "T" : "CT")})";
			context.Add( ResourceType.PrefabFile, $"entities/npcs/{name}.prefab",
				new NpcLoader( this, title, path[..^2], !terrorist ) { Tags = { "npc" } } );
		}
	}
}

sealed class NpcLoader( GameMount mount, string title, string modelPath, bool friendly ) : ResourceLoader
{
	private PrefabFile prefab;

	protected override object Load()
	{
		var uri = mount.Uri( modelPath );
		if ( Sandbox.Model.Load( uri ) is not { IsError: false } model )
			return null;

		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title )
			.WithMetadata( "Group", mount.Title ).WithMetadata( "PreviewModel", uri );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			go.Tags.Add( "npc" );

			var renderer = new GameObject( go, true, "Model" ).AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.UseAnimGraph = false;
			renderer.CreateBoneObjects = true;

			var hull = go.AddComponent<CapsuleCollider>();
			hull.Start = Vector3.Up * 14;
			hull.End = Vector3.Up * 58;
			hull.Radius = 14;
			go.AddComponent<Rigidbody>().MotionEnabled = false;
			var agent = go.AddComponent<NavMeshAgent>();
			agent.Radius = 16;
			agent.Height = 72;
			var movement = go.AddComponent<NavigationLayer>();
			movement.WalkSpeed = 110;
			movement.RunSpeed = 220;
			go.AddComponent<AnimationLayer>();
			var senses = go.AddComponent<SensesLayer>();
			senses.FieldOfView = 180;
			senses.SightRange = 2048;
			go.AddComponent<BaseNpcInventory>();

			var npc = go.AddComponent<Source2Npc>();
			npc.Renderer = renderer;
			npc.DisplayName = title;
			npc.Faction = friendly ? Factions.Ally : Factions.Enemy;
			npc.Clips = mount.Uri( "animation/anims/world" );
			npc.WalkSpeed = movement.WalkSpeed;
			npc.RunSpeed = movement.RunSpeed;
			npc.MaxHealth = npc.Health = 100;
			npc.EyeHeight = 64;

			string[] weapons = friendly ? ["m4a1", "famas", "mp9", "usp_silencer"] : ["ak47", "galilar", "mac10", "glock"];
			npc.WeaponChoices = weapons.Select( x => GameObject.GetPrefab( mount.Uri( $"entities/weapons/{x}.prefab" ) ) )
				.Where( x => x is not null )
				.ToList();
		}
		return prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( prefab );
		prefab = null;
		base.Shutdown();
	}
}
