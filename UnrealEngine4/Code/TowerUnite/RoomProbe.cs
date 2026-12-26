using System;
using System.Collections.Generic;

namespace UnrealEngine4;

/// <summary>
/// Enables a level's room probes once the scene is rendered, nearest first, one per frame. A capture takes about
/// a second to settle, and enabling one while the player walks into its room makes the room's light visibly
/// ramp; warming them up front hides that, and by the time the player moves the probes are ready.
/// </summary>
public sealed class TowerUniteProbeWarmer : Component
{
	/// <summary>Wait before the first probe: the main map's fallback probe needs a moment to bake first.</summary>
	[Property] public float Delay { get; set; } = 1.5f;

	bool _done;
	float _waited;
	int _next;
	readonly List<GameObject> _pending = [];

	protected override void OnUpdate()
	{
		if ( _done ) return;
		if ( Scene.Camera is not { } camera || !camera.IsValid() ) return;
		if ( _pending.Count == 0 )
		{
			// Let the map-wide fallback probe bake first: captures taken before any probe is lighting the scene
			// come out dark, and rooms would stay dimmer than their lamps.
			_waited += Time.Delta;
			if ( _waited < Delay ) return;
			foreach ( var root in GameObject.Children )
			{
				if ( root.Name != "ReflectionProbes" ) continue;
				foreach ( var room in root.Children )
					foreach ( var capture in room.Children )
						if ( capture.Name == "Capture" && !capture.Enabled ) _pending.Add( capture );
			}
			var from = camera.WorldPosition;
			_pending.Sort( ( a, b ) => Vector3.DistanceBetween( a.Parent.WorldPosition, from ).CompareTo( Vector3.DistanceBetween( b.Parent.WorldPosition, from ) ) );
			if ( _pending.Count == 0 ) { _done = true; return; }
		}
		// One per frame: enabling them together renders every cubemap in one frame, a hitch of seconds.
		_pending[_next++].Enabled = true;
		if ( _next >= _pending.Count ) _done = true;
	}
}
