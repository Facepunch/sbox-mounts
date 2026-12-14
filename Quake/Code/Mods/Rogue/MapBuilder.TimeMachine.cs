using System;

namespace Quake;

partial class MapBuilder
{
	private GameObject timeCore;

	private void AddTimeMachinePart( BSP.File file, BSP.Entity entity, GameObject world )
	{
		bool core = entity.TypeName == "item_time_core";
		string fileName = core ? "progs/timecore.mdl" : "progs/timemach.mdl";
		if ( Host.AssetPath( PakDir, fileName, "vmdl" ) is not { } path || Model.Load( path ) is not { IsError: false } model ) return;
		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName )
		{ WorldTransform = entity.Transform, NetworkMode = NetworkMode.Object };
		var visual = new GameObject( go, true, "Rotor" );
		var renderer = visual.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		visual.AddComponent<SpinningOrb>().Rate = core ? new Angles( 60, 60, 60 ) : new Angles( 0, 60, 0 );
		if ( core )
		{
			timeCore = go;
			RegisterRemoval( entity.TargetName, renderer );
			return;
		}
		var hull = go.AddComponent<BoxCollider>();
		hull.Scale = new Vector3( 128, 128, 144 );
		hull.Center = Vector3.Down * 72;
		var machine = go.AddComponent<Mods.Rogue.TimeMachine>();
		machine.Rotor = renderer;
		machine.LavaColors = Splash.LavaColors( Host.GetPalette( PakDir ) );
		machine.Transition = transition;
		machine.MapFloor = file.Models[0].Mins.z;
		machine.BlastSprite = Host.AssetPath( PakDir, "progs/s_explod.spr", "sprite" );
		machine.BlastSound = Host.AssetPath( PakDir, "sound/weapons/r_exp3.wav", "vsnd" );
		if ( Host.AssetPath( PakDir, "progs/timegib.mdl", "vmdl" ) is { } chunk ) machine.Chunk = Model.Load( chunk );
		wiring.Add( () => machine.Core = timeCore );
		RegisterRemoval( entity.TargetName, machine );
		Wire( entity, action => machine.OnExplosion = action );
		Wire( "timeramp", null, 0, action => machine.OnCrash = action );
		if ( transition.IsValid() )
		{
			transition.EpisodeText = "You have destroyed Quake's\nTemporal Teleporter. His assault\non Time has been defeated.";
			transition.FinaleArt = Host.AssetPath( PakDir, "gfx/finale.lmp", "vtex" );
			var view = file.Entities.FirstOrDefault( e => e.TargetName == "cameraview" );
			if ( view.TargetName is null || !corners.TryGetValue( "point1", out var first ) || !corners.TryGetValue( "point2", out var second ) ) return;
			if ( Host.AssetPath( PakDir, "progs/player.mdl", "vmdl" ) is not { } ranger || Model.Load( ranger ) is not { IsError: false } playerModel ) return;
			transition.CutsceneText = ReadFinaleText( "\nFinally, Quake's Temporal Teleporter"u8 ) ?? transition.EpisodeText;
			var camera = new GameObject( world, true, "Finale camera" ) { WorldPosition = view.Position, NetworkMode = NetworkMode.Object };
			var finale = machine.Finale = camera.AddComponent<Mods.Rogue.Finale>();
			finale.First = first.Position;
			finale.Second = second.Position;
			finale.Ranger = playerModel;
			finale.TeleportColors = TeleportColors();
			if ( Host.AssetPath( PakDir, "progs/missile.mdl", "vmdl" ) is { } missile ) finale.Missile = Model.Load( missile );
			finale.LaunchSound = Host.AssetPath( PakDir, "sound/weapons/sgun1.wav", "vsnd" );
			Wire( "timepod", null, 0, action => finale.OpenPod = action );
		}
	}
}
