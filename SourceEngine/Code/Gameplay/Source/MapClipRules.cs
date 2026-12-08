using Sandbox.Physics;

namespace Source1;

public sealed class MapClipRules : Component
{
	internal const string PlayerClip = "source1_playerclip";
	internal const string NpcClip = "source1_npcclip";
	internal const string ActorClip = "source1_actorclip";
	internal const string Debris = "source1_debris";
	internal const string CableKnot = "source1_cableknot";
	internal const string WeaponPickup = "source1_weapon";

	protected override void OnEnabled() => Ensure( Scene );

	internal static void Ensure( Scene scene )
	{
		var world = scene.PhysicsWorld;
		if ( world?.CollisionRules is {} rules && rules is not Rules )
			world.CollisionRules = new Rules( rules );
	}

	private sealed class Rules : CollisionRules
	{
		public Rules( CollisionRules original )
		{
			Defaults = new( original.Defaults );
			Pairs = new( original.Pairs );
			Defaults[CableKnot] = Defaults[PlayerClip] = Defaults[NpcClip] = Defaults[ActorClip] = Result.Ignore;
			Pairs[(PlayerClip, "player")] = Pairs[(ActorClip, "player")] = Result.Collide;
			Pairs[(NpcClip, "npc")] = Pairs[(ActorClip, "npc")] = Result.Collide;
			// Source break debris can pass through other debris as the pieces separate.
			Pairs[(Debris, Debris)] = Result.Ignore;
			// A weapon can touch the player for pickup without pushing either physics body.
			Pairs[(WeaponPickup, "player")] = Result.Trigger;
			OnValidate();
		}
	}
}
