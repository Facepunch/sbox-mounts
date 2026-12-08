using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Base;

public sealed class MoverProximityTrigger : Component, Component.ITriggerListener
{
	public enum Proximity { Player, Pawn, Any = 3, HumanPlayer = 5 }
	[Property] public Proximity Type { get; set; }
	[Property] public TimedMover[] Targets { get; set; } = [];
	[Property] public float Delay { get; set; }
	[Property] public bool Once { get; set; }

	TimeUntil nextTrigger;

	bool Relevant( GameObject other ) => Networking.IsHost && other.IsValid() &&
		(Type == Proximity.Any || other.GetComponentInParent<PlayerController>().IsValid() ||
		(Type == Proximity.Pawn && other.GetComponentInParent<BaseNpc>().IsValid()));

	void ITriggerListener.OnTriggerEnter( GameObject other )
	{
		if ( nextTrigger > 0 || !Relevant( other ) ) return;
		foreach ( var target in Targets )
			if ( target.IsValid() ) target.Open();
		nextTrigger = Delay;
		if ( Once ) Enabled = false;
	}

	void ITriggerListener.OnTriggerExit( GameObject other )
	{
		if ( !Relevant( other ) ) return;
		foreach ( var target in Targets )
			if ( target.IsValid() ) target.Release();
	}
}
