using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal void GallSwitches( EchoEncounter encounter, Control[] controls, GameObject world, PcMeshes meshes, string name )
	{
		var groups = ReadGroups();
		var boxes = groups.Find( x => x.Type == 0x426f7878 );
		Require( boxes.Count is 5 or 12 && boxes.Stride == 224 );
		var states = new Dictionary<int, Model>();
		for ( int i = 0; i < boxes.Count; i++ )
		{
			int offset = boxes.Offset + i * boxes.Stride;
			int p = objectOrigin + offset;
			int link = Big( p + 108 );
			var obj = Resolve( groups, link );
			int target = Big( objectOrigin + link + 152 );
			if ( target == 0 ) continue; // DATA15 boxes 8–10 have no relay or switch selector.
			var receiver = Resolve( groups, target );
			Require( obj.Type == Dfob && Big( objectOrigin + link + 148 ) == offset &&
				receiver.Type == 0x496e666f && controls[receiver.Index] != null );
			int root = ReadRoot( Big( p + 212 ), default ).Node;
			int selector = Pointer( Pointer( root + 16 ) );
			Require( NodeInfo( selector ) == (32, 3) );
			Model State( int slot )
			{
				// Each switch has its own selector but shares the frame nodes.
				int node = Pointer( Pointer( selector + 16 ) + 4 * slot );
				if ( !states.TryGetValue( node, out var model ) )
					states[node] = model = meshes.BuildModel( $"{name}/box{i}_{slot}", DetailParts( node ) );
				return model;
			}
			var panel = new GameObject( true, $"Gall switch {i}" );
			// The two on-board switches signal their own rotating transport.
			// Dfob holds their placement at the zero stop.
			var motion = controls[receiver.Index];
			bool onboard = motion.Kind == 1;
			panel.Parent = onboard ? world.Children.Single( child =>
				child.GetComponent<EchoControl>()?.Index == receiver.Index ) : world;
			panel.LocalPosition = (Position( objectOrigin + link + 76, true ) -
				(onboard ? motion.Position : Vector3.Zero)) * PcMeshes.Scale;
			panel.LocalRotation = Rotation.FromYaw( BitConverter.Int32BitsToSingle( Big( objectOrigin + link + 116 ) ) );
			var button = panel.AddComponent<GallSwitch>();
			button.Encounter = encounter;
			button.ObjectIndex = obj.Index;
			button.Relay = receiver.Index;
			panel.AddComponent<ModelRenderer>().Model = button.Idle = State( 0 );
			button.Pressed = State( 1 );
			panel.AddComponent<BoxCollider>().Scale = Vector3.One * PcMeshes.Scale;
		}
	}
}

public sealed class GallRegion : Component
{
	[Property] public int Region { get; set; }
}

public sealed class GallSwitch : Component, Component.IPressable
{
	[Property] public EchoEncounter Encounter { get; set; }
	[Property] public int ObjectIndex { get; set; }
	[Property] public int Relay { get; set; }
	[Property] public Model Idle { get; set; }
	[Property] public Model Pressed { get; set; }
	bool busy;
	internal void ResetPanel()
	{
		busy = false;
		GetComponent<ModelRenderer>().Model = Idle;
	}

	bool IPressable.CanPress( IPressable.Event e ) => !busy;
	bool IPressable.Press( IPressable.Event e )
	{
		if ( !Networking.IsHost || busy || !Encounter.IsValid() || !Encounter.CombatPlayer.IsValid() ||
			Encounter.Controls?[Relay] is not {} control || control.State != 0 ) return false;
		busy = true;
		GetComponent<ModelRenderer>().Model = Pressed;
		control.Trigger();
		return false;
	}
}
