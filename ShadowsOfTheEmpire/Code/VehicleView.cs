using Sandbox;

namespace ShadowsOfTheEmpire;

// Enclosed seats have no external character in the PC draw. Hide only
// scene objects, keeping animation, networking and collision active.
internal struct CabinOccupant
{
	SkinnedModelRenderer body;
	System.Collections.Generic.List<SceneObject> hidden;

	internal void Update( BaseChair chair )
	{
		var rider = chair.IsValid() ? chair.GetOccupant() : null;
		var next = rider.IsValid() ? rider.Renderer : null;
		if ( next != body || !next.IsValid() ) Release();
		if ( !next.IsValid() ) return;
		body = next;
		hidden?.RemoveAll( static obj => !obj.IsValid() );
		// Clothing can arrive after the chair. Visit just this body hierarchy.
		Hide( body.GameObject );
	}

	void Hide( GameObject node )
	{
		var renderer = node.GetComponent<ModelRenderer>();
		if ( renderer.IsValid() && renderer.SceneObject is { RenderingEnabled: true } obj )
		{
			hidden ??= new();
			if ( !hidden.Contains( obj ) ) hidden.Add( obj );
			obj.RenderingEnabled = false;
		}
		foreach ( var child in node.Children ) Hide( child );
	}

	internal void Release()
	{
		if ( hidden != null )
			foreach ( var obj in hidden )
				if ( obj.IsValid() ) obj.RenderingEnabled = true;
		this = default;
	}
}

// One local seat owns View. Never forward perspective to the simulation or
// let the native camera toggle hide a rider independently of the vehicle.
internal struct VehicleView
{
	PlayerController player;
	string button;
	bool previous, cockpit;
	internal readonly bool FirstPerson => player.IsValid() && cockpit;

	internal void Update( PlayerController occupant, bool allowPilotView, bool pressed )
	{
		if ( !occupant.IsValid() || occupant.IsProxy )
		{
			Release();
			return;
		}
		if ( player != occupant )
		{
			Release();
			player = occupant;
			button = player.ToggleCameraModeButton;
			previous = player.ThirdPerson;
			player.ToggleCameraModeButton = "";
			player.ThirdPerson = true;
		}
		if ( !allowPilotView || !pressed ) return;
		cockpit = !cockpit;
		player.ThirdPerson = !cockpit;
	}

	internal void Release()
	{
		if ( player.IsValid() )
		{
			player.ToggleCameraModeButton = button;
			player.ThirdPerson = previous;
		}
		this = default;
	}

	// Camera 4, type 1. 495A58 transforms +54 through the vehicle basis.
	// DATA03 (0,1,3) and DATA30 (23.5,6,0), PC +Y forward and +X right.
	internal static void PilotCamera( CameraComponent camera, Transform craft, bool outrider )
	{
		var offset = outrider ? new Vector3( 6,-23.5f,0 ) : new Vector3( 1,0,3 );
		camera.WorldPosition = craft.PointToWorld( offset * PcMeshes.Scale );
		camera.WorldRotation = craft.Rotation;
	}
}
