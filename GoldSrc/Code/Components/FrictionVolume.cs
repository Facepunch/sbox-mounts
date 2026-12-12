using Sandbox.Movement;

namespace GoldSrc.Maps;

public sealed class FrictionVolume : MapEntity, Component.ITriggerListener
{
	[Property] public float Multiplier { get; set; }

	readonly Dictionary<GameObject, FrictionContact> _contacts = [];

	void ITriggerListener.OnTriggerEnter( GameObject other )
	{
		if ( !other.IsValid() || _contacts.ContainsKey( other ) ) return;
		Component target = other.GetComponentInParent<PlayerController>() is { IsProxy: false } player ? player.GetComponent<MoveModeWalk>()
			: Networking.IsHost ? other.GetComponentInParent<PushableBrush>()?.GetComponent<BoxCollider>() : null;
		if ( !target.IsValid() ) return;

		var contact = target.GameObject.GetOrAddComponent<FrictionContact>();
		_contacts.Add( other, contact );
		contact.Enter( target, this );
	}

	void ITriggerListener.OnTriggerExit( GameObject other )
	{
		if ( other is not null && _contacts.Remove( other, out var contact ) && contact.IsValid() && !_contacts.ContainsValue( contact ) )
			contact.Leave( this );
	}

	protected override void OnDisabled()
	{
		foreach ( var contact in _contacts.Values )
			if ( contact.IsValid() ) contact.Leave( this );
		_contacts.Clear();
	}
}

[Hide]
public sealed class FrictionContact : Component
{
	// A save inside a volume contains the scaled movement settings. Keep the originals with the affected object.
	[Property, Hide] public Component Target { get; set; }
	[Property, Hide] public float? OriginalFriction { get; set; }
	[Property, Hide] public float GroundAcceleration { get; set; }
	[Property, Hide] public float AirAcceleration { get; set; }

	readonly List<FrictionVolume> _volumes = [];

	internal void Enter( Component target, FrictionVolume volume )
	{
		if ( _volumes.Contains( volume ) ) return;
		if ( !Target.IsValid() )
		{
			Target = target;
			if ( target is MoveModeWalk walk )
			{
				OriginalFriction = walk.Friction;
				GroundAcceleration = walk.GroundAcceleration;
				AirAcceleration = walk.AirAcceleration;
			}
			else OriginalFriction = ((Collider)target).Friction;
		}
		_volumes.Add( volume );
		Apply();
	}

	internal void Leave( FrictionVolume volume )
	{
		if ( !_volumes.Remove( volume ) ) return;
		Apply();
		if ( _volumes.Count == 0 ) Destroy();
	}

	protected override void OnStart()
	{
		if ( _volumes.Count > 0 ) return;
		Apply();
		Destroy();
	}

	void Apply()
	{
		if ( !Target.IsValid() ) return;
		float? multiplier = _volumes.Count > 0 ? _volumes[^1].Multiplier : null;
		if ( Target is Collider collider ) collider.Friction = multiplier ?? OriginalFriction;
		else if ( Target is MoveModeWalk walk )
		{
			var scale = multiplier ?? 1;
			walk.Friction = OriginalFriction.Value * scale;
			walk.GroundAcceleration = GroundAcceleration * scale;
			walk.AirAcceleration = AirAcceleration * scale;
		}
	}
}
