using System.Collections.Generic;
using System.Linq;
using Mgs2Tanker.Formats;
using Sandbox;

namespace Mgs2Tanker;

/// <summary>
/// A door that opens when someone walks up to it: within <see cref="Reach"/> of a player (or, with none, the camera)
/// it swings a quarter turn away from them and lets them through, and shuts once they've gone. The game moves its
/// doors in code, not from motion files, so the move is the mount's own. Every part under the door (its leaf and
/// handle) turns together on one hinge: the edge of the leaf farthest from the handle, or its low edge without one.
/// </summary>
public sealed class Mgs2Door : Component
{
	/// <summary>How near (inches, about 2.5 m across and 2 m up or down) someone opens the door.</summary>
	[Property] public float Reach { get; set; } = 100;

	/// <summary>How it opens.</summary>
	[Property] public DoorKind Kind { get; set; } = DoorKind.Swing;

	/// <summary>Seconds to open or shut fully.</summary>
	[Property] public float Seconds { get; set; } = 0.5f;

	bool _open;
	float _amount;   // 0 shut … 1 open
	float _sign = 1;   // which way it swings, chosen when it opens
	Vector3? _centre;   // world space, taken while shut
	readonly List<(GameObject Go, Vector3 Pos, Rotation Rot)> _parts = new();
	Vector3 _hinge, _free;   // door space: the hinge edge and the leaf's far edge, at mid height

	protected override void OnFixedUpdate()
	{
		var people = Scene.GetAllComponents<PlayerController>().Select( p => p.WorldPosition + Vector3.Up * 32 ).ToList();
		if ( people.Count == 0 && Scene.Camera is { } cam ) people.Add( cam.WorldPosition );
		Check( people );
	}

	protected override void OnUpdate()
	{
		if ( Seconds <= 0 ) return;
		float target = _open ? 1 : 0;
		if ( _amount == target ) return;
		_amount = MathX.Approach( _amount, target, Time.Delta / Seconds );
		Pose();
	}

	/// <summary>Where the door is (world space, its leaf's centre while shut), or null before it has a model.</summary>
	public Vector3? Centre { get { Setup(); return _centre; } }

	bool Setup()
	{
		if ( _parts.Count > 0 ) return true;
		var renderers = GetComponentsInChildren<ModelRenderer>( true ).Where( r => r.Model is not null ).ToList();
		if ( renderers.Count == 0 ) return false;
		foreach ( var r in renderers ) _parts.Add( (r.GameObject, r.GameObject.LocalPosition, r.GameObject.LocalRotation) );

		// The leaf is the biggest part; its width runs along whichever of its level axes is longer.
		var leaf = renderers.OrderByDescending( r => r.Model.Bounds.Size.x * r.Model.Bounds.Size.y * r.Model.Bounds.Size.z ).First();
		var b = leaf.Model.Bounds;
		bool alongX = b.Size.x >= b.Size.y;
		Vector3 Edge( bool low ) => alongX
			? new Vector3( low ? b.Mins.x : b.Maxs.x, b.Center.y, b.Center.z )
			: new Vector3( b.Center.x, low ? b.Mins.y : b.Maxs.y, b.Center.z );
		Vector3 ToDoor( Vector3 p ) => leaf.GameObject.LocalPosition + leaf.GameObject.LocalRotation * p;
		Vector3 lo = ToDoor( Edge( true ) ), hi = ToDoor( Edge( false ) );
		_hinge = lo; _free = hi;
		var handle = renderers.FirstOrDefault( r => r != leaf && StageProps.IsDoorHandle( r.GameObject.Name ) );
		if ( handle is not null )
		{
			var h = handle.GameObject.LocalPosition + handle.GameObject.LocalRotation * handle.Model.Bounds.Center;
			if ( (h - lo).WithZ( 0 ).Length < (h - hi).WithZ( 0 ).Length ) { _hinge = hi; _free = lo; }
		}
		_centre = leaf.Bounds.Center;
		return true;
	}

	/// <summary>Opens the door if any of <paramref name="people"/> (world positions) is within reach, else shuts it.</summary>
	/// <param name="instant">Jump to the end instead of moving there.</param>
	public void Check( IEnumerable<Vector3> people, bool instant = false )
	{
		if ( Centre is not { } centre ) return;
		var near = people.Where( p => (p - centre).WithZ( 0 ).Length < Reach && System.MathF.Abs( p.z - centre.z ) < Reach )
			.OrderBy( p => (p - centre).Length ).ToList();
		bool open = near.Count > 0;
		if ( open != _open )
		{
			_open = open;
			if ( open )
			{
				// Swing away from whoever opened it: whichever way leaves the far edge farther from them.
				var who = WorldTransform.PointToLocal( near[0] ).WithZ( _hinge.z );
				Vector3 Swung( float s ) => _hinge + Rotation.FromYaw( 90 * s ) * (_free - _hinge);
				if ( _amount == 0 ) _sign = (Swung( 1 ) - who).Length >= (Swung( -1 ) - who).Length ? 1 : -1;
				// Out of the way at once when opening, back only once shut: no one is pushed by a moving door.
				foreach ( var c in GetComponentsInChildren<Collider>( true ) ) c.Enabled = false;
			}
		}
		if ( instant ) { _amount = _open ? 1 : 0; Pose(); }
	}

	/// <summary>Whether the door is open (or opening) now.</summary>
	public bool IsOpen => _open;

	/// <summary>How far open it is now: 0 shut, 1 fully open.</summary>
	public float Amount => _amount;

	void Pose()
	{
		if ( !Setup() ) return;
		float t = _amount * _amount * (3 - 2 * _amount);   // ease in and out
		var turn = Rotation.FromYaw( 90 * _sign * t );
		foreach ( var (go, pos, rot) in _parts )
		{
			go.LocalPosition = _hinge + turn * (pos - _hinge);
			go.LocalRotation = turn * rot;
		}
		if ( _amount == 0 && !_open ) foreach ( var c in GetComponentsInChildren<Collider>( true ) ) c.Enabled = true;
	}
}
