using System;

namespace Source1;

/// <summary>Source point_viewcontrol. The map can animate the camera through its parent attachment.</summary>
[Hide]
public sealed class MapViewControl : Component, IMapInput, IMapOutputs, ICameraModifier
{
	[Property] public bool Ride { get; set; }
	[Property] public bool TakeControl { get; set; }
	[Property] public bool WaitForInput { get; set; }
	[Property] public float Wait { get; set; }
	[Property] public string Target { get; set; }
	[Property] public Doo OnEndFollow { get; set; }

	[Sync( SyncFlags.FromHost )] public PlayerController Viewer { get; private set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( ChangeView ) )] public bool Viewing { get; private set; }

	TimeUntil _end;
	GameObject _target;
	CameraComponent _camera;
	bool _hadViewmodel, _hadFirstPerson;
	IDisposable _input, _fixedInput;

	void IMapOutputs.Wire( Func<string, bool, Doo> output ) => OnEndFollow = output( "OnEndFollow", false );

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"enable" when !Ride => this.Call( nameof( BeginView ), MapInputs.User( hasUser ) ),
		"disable" when !Ride => this.Call( nameof( EndView ) ),
		"entervehicle" or "entervehicleimmediate" when Ride => this.Call( nameof( BeginView ), MapInputs.User( hasUser ) ),
		"exitvehicle" when Ride => this.Call( nameof( EndView ) ),
		_ => null
	};

	public void BeginView( GameObject user )
	{
		if ( !Networking.IsHost || Viewing ) return;
		var viewer = user?.GetComponentInParent<PlayerController>();
		foreach ( var other in Scene.GetAllComponents<MapViewControl>() )
			if ( other.Viewing && (!viewer.IsValid() || !other.Viewer.IsValid() || other.Viewer == viewer) )
				other.EndView();

		Viewer = viewer;
		_end = Wait;
		Viewing = true;
	}

	public void EndView()
	{
		if ( !Networking.IsHost || !Viewing ) return;
		Viewing = false;
		Viewer = null;
		if ( OnEndFollow is not null ) RunDoo( OnEndFollow );
	}

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost && Viewing && ((!WaitForInput && _end <= 0) || (Viewer is not null && !Viewer.IsValid())) )
			EndView();
	}

	void ChangeView( bool previous, bool viewing )
	{
		Restore();
		if ( !viewing || !Active ) return;

		if ( !string.IsNullOrWhiteSpace( Target ) )
			_target = Scene.Directory.FindByName( Target ).FirstOrDefault();
		if ( !TakeControl || Application.IsDedicatedServer ) return;
		_input = Scene.AddHook( GameObjectSystem.Stage.StartUpdate, -100, BlockInput, nameof( MapViewControl ), "Camera input" );
		_fixedInput = Scene.AddHook( GameObjectSystem.Stage.StartFixedUpdate, -100, BlockInput, nameof( MapViewControl ), "Camera movement" );
	}

	bool IsLocal => Viewing && (Viewer is null || (Viewer.IsValid() && !Viewer.IsProxy));

	void BlockInput()
	{
		if ( !IsLocal || Scene != Game.ActiveScene ) return;
		Input.Suppressed = true;
	}

	int ICameraModifier.CameraOrder => 200;

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( !IsLocal || camera != Scene.Camera ) return;
		if ( _camera != camera )
		{
			RestoreCamera();
			_camera = camera;
			_hadViewmodel = camera.RenderExcludeTags.Has( "viewmodel" );
			_hadFirstPerson = camera.RenderExcludeTags.Has( "firstperson" );
			camera.RenderExcludeTags.Add( "viewmodel" );
			camera.RenderExcludeTags.Add( "firstperson" );
		}
		view.Position = WorldPosition;
		view.Rotation = _target.IsValid() ? Rotation.LookAt( _target.WorldPosition - WorldPosition ) : WorldRotation;
	}

	void RestoreCamera()
	{
		if ( !_camera.IsValid() ) return;
		if ( !_hadViewmodel ) _camera.RenderExcludeTags.Remove( "viewmodel" );
		if ( !_hadFirstPerson ) _camera.RenderExcludeTags.Remove( "firstperson" );
		_camera = null;
	}

	void Restore()
	{
		RestoreCamera();
		_input?.Dispose();
		_fixedInput?.Dispose();
		_input = _fixedInput = null;
		_target = null;
	}

	protected override void OnEnabled() => ChangeView( false, Viewing );
	protected override void OnDisabled() => Restore();
}
