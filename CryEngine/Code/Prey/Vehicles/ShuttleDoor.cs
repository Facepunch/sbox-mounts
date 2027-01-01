using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Prey.Maps;

namespace Prey.Vehicles;

/// <summary>One of the shuttle's doors. The one in its side goes by what the host says, and those inside stay the way they are.</summary>
[Title( "Shuttle Door" ), Category( "Prey" ), Icon( "sensor_door" ), Hide]
public sealed class ShuttleDoor : Component, Component.IPressable
{
	static readonly string[] Heard = { "Play_Obj_Door_Freezer_Open", "Play_Obj_Door_Freezer_Close" };

	/// <summary>It's the way in and out, and not one of those inside.</summary>
	[Property] public bool Outer { get; set; }

	/// <summary>One of those inside stays open.</summary>
	[Property] public bool StaysOpen { get; set; }

	readonly List<(SceneObject Drawn, int Bone)> pieces = new();
	readonly List<BoxCollider> leaves = new();
	DoorSource source;
	Shuttle shuttle;
	bool open;
	float at;

	Shuttle Its => shuttle.IsValid() ? shuttle : shuttle = GetComponentInParent<Shuttle>();

	/// <summary>Gives it its looks and what's solid of it, once those have been read.</summary>
	internal void Dress( ShuttleSource from )
	{
		source = Outer ? from.Door : from.InnerDoor;
		if ( source is null || leaves.Count > 0 )
			return;
		foreach ( var box in source.Leaves )
		{
			var leaf = AddComponent<BoxCollider>();
			leaf.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked;
			(leaf.Center, leaf.Scale) = (box.Center, Vector3.Max( box.Size, 2 ));
			leaves.Add( leaf );
		}
		open = Outer ? Its.Open : StaysOpen;
		at = Frames.Length - 1;
		Show();
		Pose();
	}

	Transform[][] Frames => open ? source.Opening : source.Closing;

	void Show()
	{
		if ( Application.IsHeadless || pieces.Count > 0 || PreyGameMount.Current is not { } host )
			return;
		var models = Outer ? host.Station.GetDoor( ShuttleSource.DoorFile, "open", source ) : host.Station.GetDoor( ShuttleSource.InnerDoorFile, "interior_open", source );
		for ( int i = 0; i < models.Length; i++ )
		{
			if ( models[i] is { MeshCount: > 0 } model )
				pieces.Add( (new SceneObject( Scene.SceneWorld, model, WorldTransform ), source.Pieces[i].Bone) );
		}
	}

	protected override void OnEnabled()
	{
		if ( source is not null )
			Show();
	}

	protected override void OnUpdate()
	{
		if ( source is null || !Its.IsValid() )
			return;
		if ( Outer && open != Its.Open )
		{
			// From where it is, if it's still on its way
			float along = at / MathF.Max( Frames.Length - 1, 1 );
			open = Its.Open;
			at = (1 - along) * (Frames.Length - 1);
			TyphonSpot.Leave( Scene, WorldPosition + WorldRotation.Up * 40, new[] { Heard[open ? 0 : 1] } );
		}
		at = MathF.Min( at + Time.Delta * source.Rate, Frames.Length - 1 );
		float done = at / MathF.Max( Frames.Length - 1, 1 );
		foreach ( var leaf in leaves )
			leaf.Enabled = open ? done < 0.4f : done > 0.6f;
	}

	/// <summary>It goes along with the shuttle, which may have moved since.</summary>
	protected override void OnPreRender() => Pose();

	void Pose()
	{
		if ( source is null || pieces.Count == 0 )
			return;
		int frame = Math.Clamp( (int)at, 0, Frames.Length - 1 ), next = Math.Min( frame + 1, Frames.Length - 1 );
		var its = WorldTransform;
		foreach ( var (piece, bone) in pieces )
			piece.Transform = its.ToWorld( global::Transform.Lerp( Frames[frame][bone], Frames[next][bone], at - frame, true ) );
	}

	protected override void OnDisabled()
	{
		foreach ( var (piece, _) in pieces )
			piece.Delete();
		pieces.Clear();
	}

	// It's worked by hand, and just the same from outside as from inside
	bool CanUse( IPressable.Event e ) => Outer && Its is { IsValid: true, Ready: true } && e.Source is PlayerController player && player.GetComponentInParent<BaseChair>() is null;

	bool IPressable.CanPress( IPressable.Event e ) => CanUse( e );

	bool IPressable.Press( IPressable.Event e )
	{
		if ( !CanUse( e ) )
			return false;
		Its.AskForDoor();
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
	{
		if ( Outer && Its is { IsValid: true, Ready: false } )
			return new IPressable.Tooltip( "TranStar Shuttle", "hourglass_top", "Loading", false );
		if ( !CanUse( e ) )
			return null;
		bool inside = Its.Inside( ((PlayerController)e.Source).EyeTransform.Position );
		return new IPressable.Tooltip( Its.Open ? "Shut the door" : "Open the door", "sensor_door", Its.Open && !inside ? "Walk up to it to climb in" : "" );
	}
}
