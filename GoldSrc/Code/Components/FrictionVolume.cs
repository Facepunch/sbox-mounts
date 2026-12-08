using System.Runtime.CompilerServices;
using Sandbox.Movement;

namespace GoldSrc.Maps;

public sealed class FrictionVolume : MapEntity, Component.ITriggerListener
{
	[Property] public float Multiplier { get; set; }

	private sealed class ContactState
	{
		internal readonly List<FrictionVolume> Volumes = [];
		readonly System.Action<float?> _apply;

		internal ContactState( Component target )
		{
			if ( target is Collider collider )
			{
				var original = collider.Friction;
				_apply = value => collider.Friction = value ?? original;
				return;
			}
			var walk = (MoveModeWalk)target;
			var friction = walk.Friction;
			var ground = walk.GroundAcceleration;
			var air = walk.AirAcceleration;
			_apply = value =>
			{
				var scale = value ?? 1;
				walk.Friction = friction * scale;
				walk.GroundAcceleration = ground * scale;
				walk.AirAcceleration = air * scale;
			};
		}

		internal void Apply() => _apply( Volumes.Count > 0 ? Volumes[^1].Multiplier : null );
	}

	static readonly ConditionalWeakTable<Component, ContactState> States = new();
	readonly Dictionary<GameObject, Component> _contacts = [];

	void ITriggerListener.OnTriggerEnter( GameObject other )
	{
		if ( !other.IsValid() ) return;
		Component target = other.GetComponentInParent<PlayerController>() is { IsProxy: false } player ? player.GetComponent<MoveModeWalk>()
			: Networking.IsHost ? other.GetComponentInParent<PushableBrush>()?.GetComponent<BoxCollider>() : null;
		if ( !target.IsValid() || !_contacts.TryAdd( other, target ) ) return;
		var state = States.GetValue( target, static x => new ContactState( x ) );
		if ( state.Volumes.Contains( this ) ) return;
		state.Volumes.Add( this );
		state.Apply();
	}

	void ITriggerListener.OnTriggerExit( GameObject other )
	{
		if ( other is not null && _contacts.Remove( other, out var target ) && !_contacts.ContainsValue( target ) ) Leave( target );
	}

	void Leave( Component target )
	{
		if ( !States.TryGetValue( target, out var state ) || !state.Volumes.Remove( this ) ) return;
		if ( target.IsValid() ) state.Apply();
		if ( state.Volumes.Count == 0 ) States.Remove( target );
	}

	protected override void OnDisabled()
	{
		foreach ( var target in _contacts.Values ) Leave( target );
		_contacts.Clear();
	}
}
