using Sandbox;
using Sandbox.Mapping;

namespace SourceEngine2.Base;

[Hide]
sealed class MoverTrigger : Component, Component.ITriggerListener
{
	[Property] public Door Door { get; set; }
	[Property] public PathMover Mover { get; set; }
	[Property] public float Delay { get; set; }

	void ITriggerListener.OnTriggerEnter( GameObject other )
	{
		if ( !Networking.IsHost || !other.GetComponentInParent<PlayerController>().IsValid() ) return;
		if ( Door.IsValid() ) Door.Open( other );
		if ( Mover.IsValid() ) Mover.Begin( Delay );
		Enabled = false;
	}
}
