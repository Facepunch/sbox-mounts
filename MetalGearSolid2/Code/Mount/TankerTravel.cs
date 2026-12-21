using System.Linq;
using Mgs2Tanker.Formats;
using Sandbox;

namespace Mgs2Tanker;

public sealed class TankerTravel : Component, Component.IPressable
{
	[Property] public string Stage { get; set; }
	static Landing? _pending;
	static RealTimeSince _requested;
	Passage[] _exits;
	TankerApproach[] _approaches;
	bool _arriving;
	bool _released;

	// At a doorway the default near plane can cut through the leaf or
	// frame. Restore the previous value if this scene releases the camera.
	const float NearLimit = 2;
	CameraComponent _camera;
	float _originalNear;

	protected override void OnPreRender()
	{
		var camera = Scene.Camera;
		if ( camera != _camera )
		{
			ReleaseCamera();
			_camera = camera;
		}
		if ( !camera.IsValid() || camera.ZNear <= NearLimit ) return;
		_originalNear = camera.ZNear;
		camera.ZNear = NearLimit;
	}

	void ReleaseCamera()
	{
		if ( _camera.IsValid() && _camera.ZNear == NearLimit && _originalNear > NearLimit )
			_camera.ZNear = _originalNear;
		_camera = null;
		_originalNear = 0;
	}

	protected override void OnDisabled() => ReleaseCamera();

	static Vector3 Position( Landing p ) => new( p.X, p.Y, p.Z );

	protected override void OnStart()
	{
		_exits = TankerPassages.From( Stage ).ToArray();
		_approaches = _exits.Select( _ => new TankerApproach() ).ToArray();
		if ( _pending is not { } at || at.Stage != Stage || _requested > 90 || Scene.IsEditor ) return;
		_arriving = true;
		WorldPosition = Position( at );
		WorldRotation = Rotation.FromYaw( at.Yaw );
	}

	protected override void OnUpdate()
	{
		if ( _pending.HasValue && _requested > 90 ) _pending = null;
		var player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => !p.IsProxy );
		if ( !player.IsValid() ) return;
		if ( _arriving && _pending is { } dest && dest.Stage == Stage )
		{
			_arriving = false;
			_pending = null;
			player.WorldPosition = Position( dest );
			player.EyeAngles = new Angles( 0, dest.Yaw, 0 );
			player.WishVelocity = Vector3.Zero;
			if ( player.Body.IsValid() ) player.Body.Velocity = Vector3.Zero;
			player.GameObject.Transform.ClearInterpolation();
			Log.Info( $"Tanker arrived {Stage} at {player.WorldPosition}" );
			return;
		}
		if ( _pending.HasValue ) return;
		string button = string.IsNullOrEmpty( player.UseButton ) ? "use" : player.UseButton;
		if ( !Input.Down( button ) ) _released = true;
		var best = Nearest( player );
		for ( int i = 0; i < _exits.Length; i++ )
		{
			var link = _exits[i];
			var delta = new Vector3( link.TriggerX, link.TriggerY, link.From.Z ) - player.WorldPosition;
			var distance = delta.WithZ( 0 ).Length;
			bool atDoor = best == link && (!link.AftDoor || distance <= 24);
			if ( _approaches[i].Enter( distance, delta.z, atDoor ) && Travel( link.To ) ) return;
		}
		if ( best is not { } exit ) return;
		DebugOverlay.ScreenText( new Vector2( Screen.Width * 0.5f, Screen.Height * 0.74f ),
			$"Use  ·  {TankerStages.AreaName( exit.To.Stage )} ({exit.To.Stage})", 18, TextFlag.CenterTop, Color.White, 0 );
		if ( _released && Input.Pressed( button ) ) Travel( exit.To );
	}

	Passage? Nearest( PlayerController player )
	{
		Passage? best = null;
		float distance = 74;
		foreach ( var link in _exits )
		{
			var d = Position( link.From ) - player.WorldPosition;
			if ( System.MathF.Abs( d.z ) > 34 || d.Length >= distance ) continue;
			if ( Scene.Trace.Ray( player.WorldPosition + Vector3.Up * 38, Position( link.From ) + Vector3.Up * 32 )
				.IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger" ).Run().Hit ) continue;
			best = link;
			distance = d.Length;
		}
		return best;
	}

	public bool CanPress( Component.IPressable.Event e ) => e.Source is PlayerController player && Nearest( player ) is not null;
	public bool Press( Component.IPressable.Event e ) => e.Source is PlayerController player && !player.IsProxy && Nearest( player ) is { } exit && Travel( exit.To );

	bool Travel( Landing target )
	{
		if ( _pending.HasValue || !Networking.IsHost || !_exits.Any( e => e.To == target ) ) return false;
		var options = new SceneLoadOptions { ShowLoadingScreen = true };
		var path = $"mount://mgs2tanker/maps/{target.Stage}.scene";
		if ( !options.SetScene( path ) )
		{
			Log.Warning( $"Tanker cannot load {path}" );
			return false;
		}
		Log.Info( $"Tanker leaving {Stage} for {target.Stage}" );
		_pending = target;
		_requested = 0;
		if ( Game.ChangeScene( options ) ) return true;
		_pending = null;
		return false;
	}
}
