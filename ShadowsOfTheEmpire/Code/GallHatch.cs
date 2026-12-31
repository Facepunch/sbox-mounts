using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

// The encounter owns only the DATA15 hatch. Both combatants resolve their
// own existing GallBank, including on cold load and after remount.
internal sealed class GallDuel : ResourceLoader<GameMount>
{
	internal const string Id = "entities/npcs/boba_fett_encounter";
	const string File = "mount://sote/" + Id + ".prefab";
	PrefabFile prefab;
	readonly List<Resource> resources = new();
	internal Model[] Panels;
	internal Model Opening;
	internal Material Interior;
	internal float Speed, Travel;

	internal static GallDuel Current()
	{
		if ( Sandbox.Mounting.Directory.Get( "sote" )?.GetByPath( File ) is not GallDuel loader || loader.IsShutdown ) return null;
		if ( loader.Panels == null ) PrefabFile.Load( File );
		return loader.Panels == null ? null : loader;
	}

	protected override object Load()
	{
		if ( IsShutdown || prefab != null ) return prefab;
		var foot = GallBank.Current( false )?.Actor;
		var ship = GallBank.Current( true )?.Actor;
		if ( foot == null || ship == null ) return null;
		using var data = Host.OpenData( "DATA15.DLL" );
		using var exe = Host.OpenData( "Shadows.exe" );
		var level = LevelData.Read( data );
		var regions = level.ReadRegions();
		var controls = level.Controls( regions, true );
		var staged = new List<Resource>();
		var meshes = new PcMeshes( level, new PcPictures( exe ), "sote/npcs/hatch", staged );
		var panels = new Model[2];
		for ( int i = 0; i < 2; i++ )
		{
			var c = controls[46+i];
			if ( c.RegionId != 82+i || c.Axis != Vector3.Left * (2*i-1) || c.Speed != 20 || c.Stops[2] != 35 ) return null;
			var parts = level.MovingParts( regions[c.RegionId], out _ );
			// 1244/1246 have only a lower face and an edge. The independent
			// tag 15 roots 1243/1245 carry the textured upper quads.
			parts.AddRange( level.MovingParts( regions[c.RegionId], out _, 15 ) );
			panels[i] = meshes.BuildModel( $"sote/npcs/hatch/leaf{i}", parts );
		}
		// Reuse the matching flat top (1245) as the shader's projection
		// surface only. No BSP edits, extra physical floor or mission relays.
		var opening = meshes.BuildModel( "sote/npcs/hatch/opening", level.MovingParts( regions[82], out _, 15 ) );
		var interior = Material.Create( "sote/npcs/hatch/shaft", "shaders/sote_hatch.shader" );
		staged.Add( interior );
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", "Boba Fett + Slave I" );
		using ( builder.Scope() )
		{
			var root = new GameObject( true, "Boba Fett + Slave I" );
			MenuPortrait.Frame( root, -135 );
			var hatch = root.AddComponent<GallHatch>();
			var hunter = GallBank.Create( false, null, foot );
			hunter.GameObject.Parent = root;
			hatch.Hunter = hunter;
			var craft = GallBank.Create( true, null, ship );
			craft.GameObject.Parent = root;
			// Preview only. OnStart restores the dock transform before play.
			craft.LocalPosition = new Vector3( -65, 65, 147 );
			craft.LocalRotation = Rotation.FromYaw( -45 );
			craft.LocalScale = Vector3.One * .39f;
			hatch.Craft = craft;
		}
		var result = builder.Create();
		resources.AddRange( staged );
		Speed = controls[46].Speed;
		Travel = controls[46].Stops[2] - controls[46].Stops[1];
		Opening = opening;
		Interior = interior;
		Panels = panels;
		return prefab = result;
	}

	protected override void Shutdown()
	{
		if ( prefab != null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
		Panels = null;
		Opening = null;
		Interior = null;
		resources.Clear();
		base.Shutdown();
	}
}

public sealed class GallHatch : Component
{
	[Property] public GallBoss Hunter { get; set; }
	[Property] public GallBoss Craft { get; set; }
	[Sync( SyncFlags.FromHost )] public float Open { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Phase { get; private set; }
	const float Unit = PcMeshes.Scale;
	GallDuel bank;
	ModelRenderer left, right, shaft;
	float retry;
	internal Vector3 Center => WorldPosition;

	protected override void OnStart()
	{
		if ( !MountedNpc.IsGameplay( Scene ) ) return;
		if ( Networking.IsHost )
		{
			var floor = Scene.Trace.Ray( WorldPosition + Vector3.Up * 32, WorldPosition - Vector3.Up * 1200 )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "npc", "player", "trigger" ).Run();
			if ( floor.Hit && !floor.StartedSolid ) WorldPosition = floor.EndPosition;
			Craft.GameObject.Enabled = false;
			Craft.LocalScale = Vector3.One;
			Craft.LocalRotation = Rotation.Identity;
			Craft.LocalPosition = Vector3.Down * 32 * Unit;
			Hunter.LocalPosition = Vector3.Up * 4;
		}
		ModelRenderer Surface( string name )
		{
			var obj = new GameObject( GameObject, true, name );
			obj.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			return obj.AddComponent<ModelRenderer>();
		}
		left = Surface( "Gall 46" );
		right = Surface( "Gall 47" );
		shaft = Surface( "Gall opening" );
		Bind();
		Pose();
	}

	void Bind()
	{
		bank = GallDuel.Current();
		if ( bank == null ) return;
		left.Model = bank.Panels[0];
		right.Model = bank.Panels[1];
		shaft.Model = bank.Opening;
		shaft.MaterialOverride = bank.Interior;
		shaft.LocalScale = new Vector3( 1, 2, 1 );
		shaft.LocalPosition = Vector3.Up * (1 - Unit);
	}

	void Pose()
	{
		var axis = WorldRotation.Forward;
		shaft.Attributes.Set( "Hatch", new Vector4( WorldPosition.x, WorldPosition.y, axis.x, axis.y ) );
		shaft.Enabled = Open > 0;
		var offset = Vector3.Left * (15.5f + Open) * Unit;
		left.LocalPosition = Vector3.Up * (3 - Unit) - offset;
		right.LocalPosition = Vector3.Up * (3 - Unit) + offset;
	}

	internal void Release( GallBoss actor )
	{
		if ( actor == Hunter && Phase == 0 ) Phase = 1;
		else if ( actor == Craft ) GameObject.Destroy();
	}

	internal void Opening( GallBoss actor )
	{
		if ( actor == Hunter || actor == Craft ) actor.Encounter.Play( EchoEncounter.Cue.Door, Center );
	}

	protected override void OnFixedUpdate()
	{
		if ( Scene.IsEditor || left == null ) return;
		if ( bank?.Panels == null )
		{
			if ( Time.Now < retry ) return;
			retry = Time.Now + 1;
			Bind();
			if ( bank == null ) return;
		}
		if ( Networking.IsHost )
		{
			if ( (Phase == 0 && !Hunter.IsValid()) || !Craft.IsValid() ) { GameObject.Destroy(); return; }
			bool open = Phase == 1 || Phase == 2 || (Phase == 0 && Hunter.Health <= 0) || (Phase == 3 && Craft.Health <= 0);
			Open = Math.Clamp( Open + (open ? 1 : -1) * bank.Speed * Time.Delta, 0, bank.Travel );
			if ( Phase == 1 && Open >= bank.Travel )
			{
				Phase = 2;
				Craft.GameObject.Enabled = true;
			}
			if ( Phase == 2 && Craft.LocalPosition.z >= 32 * Unit )
			{
				Phase = 3;
				Opening( Craft );
			}
		}
		Pose();
	}
}
