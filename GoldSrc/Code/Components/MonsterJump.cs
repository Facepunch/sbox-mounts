using Sandbox.Npcs;

namespace GoldSrc.Maps;

[Title( "GoldSrc Monster Jump" )]
public sealed class MonsterJump : MapEntity, Component.ITriggerListener
{
	[Property] public Collider Volume { get; set; }
	[Property] public Vector3 Velocity { get; set; }
	private bool _closeAfterTouch;

	public override void Trigger( GameObject activator = null )
	{
		if ( Volume.IsValid() && !string.IsNullOrEmpty( TargetName ) ) Volume.Enabled = !Volume.Enabled;
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || !CanTrigger || !Volume.IsValid() || !Volume.Enabled || !other.IsValid() ) return;
		var npc = other.GetComponentInParent<BaseNpc>();
		if ( !npc.IsValid() ) return;
		npc.WorldPosition += Vector3.Up;
		npc.Launch( Velocity );
		_closeAfterTouch = true;
	}

	protected override void OnFixedUpdate()
	{
		if ( !_closeAfterTouch ) return;
		_closeAfterTouch = false;
		if ( Volume.IsValid() ) Volume.Enabled = false;
	}
}
