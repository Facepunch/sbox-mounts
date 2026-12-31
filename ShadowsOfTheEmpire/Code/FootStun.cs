using Sandbox;
using Sandbox.Npcs;

namespace ShadowsOfTheEmpire;

// A single host-local restraint per affected BaseNpc. Other carriers
// retain priority. Never switch off the NPC's damage or death handlers.
public sealed class FootStun : Component
{
	BaseNpc subject;
	Vector3 position;
	float expires;

	internal static bool Apply( BaseNpc npc )
	{
		if ( !Networking.IsHost || !npc.IsValid() || npc is MountedNpc || !npc.Enabled || npc.Health <= 0 || npc.IsSeated ) return false;
		if ( npc.PhysicsCarrier.IsValid() )
		{
			var active = npc.PhysicsCarrier.GetComponent<FootStun>();
			if ( active.IsValid() && active.subject == npc ) active.expires = Time.Now + 10;
			return false;
		}
		var anchor = new GameObject( false, "SOTE stun" );
		anchor.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		var hold = anchor.AddComponent<FootStun>();
		hold.subject = npc;
		anchor.WorldPosition = hold.position = npc.WorldPosition;
		hold.expires = Time.Now + 10;
		anchor.Enabled = true;
		npc.StartCarry( anchor );
		if ( npc.PhysicsCarrier == anchor ) return true;
		anchor.Destroy();
		return false;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !subject.IsValid() || !subject.Enabled || subject.PhysicsCarrier != GameObject ||
			subject.Health <= 0 || Time.Now >= expires )
		{
			GameObject.Destroy();
			return;
		}
		if ( subject.GetComponent<Rigidbody>() is { MotionEnabled: true } body ) body.Velocity = Vector3.Zero;
		subject.WorldPosition = position;
	}

	protected override void OnDisabled()
	{
		if ( subject.IsValid() && subject.PhysicsCarrier == GameObject ) subject.StopCarry( GameObject );
		subject = null;
	}
}
