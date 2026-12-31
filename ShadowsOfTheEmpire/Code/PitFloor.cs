using Sandbox;
using Sandbox.Npcs;

namespace ShadowsOfTheEmpire;

// Specific tag 1 collision records, never region-wide or a world-height test.
// DATA04 region 98 has both the walkable ice ramp and an invisible bottom.
public sealed class PitFloor : Component
{
	[Property] public bool Train { get; set; }

	internal static bool IsBottom( int section, int record ) => section switch
	{
		4 => record is 255 or 260 or 279 or 297 or 307,
		5 => record is 256 or 270 or 434 or 445 or 448 or 459 or 462 or 482 or 520 or 550 or 552 or 554 or 557
			or 659 or 697 or 727 or 730 or 732 or 734 or 737 or 752 or 775 or 777 or 897 or 899 or 903 or 905,
		10 => record == 175,
		14 => record is 269 or 279 or 313 or 320 or 327 or 348 or 361 or 368 or 378 or 401 or 414 or 451 or 461,
		15 => record is 339 or 461 or 462 or 577 or 590,
		_ => false
	};

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Scene.IsEditor ) return;
		// TrainRun already handles passengers, including its respawn sequence.
		if ( !Train )
		{
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			{
				if ( !player.Active || player.GroundObject != GameObject ||
					player.GetComponentInParent<IDamageable>() is not { Health: > 0 } victim ) continue;
				victim.OnDamage( new DamageInfo( 400000, GameObject, null ) { Position = player.WorldPosition } );
			}
		}
		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
		{
			if ( npc.Active && npc.Health > 0 && npc.GroundObject == GameObject )
				npc.Health = 0;
		}
	}
}
