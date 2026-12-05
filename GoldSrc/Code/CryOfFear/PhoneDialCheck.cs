using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

/// <summary>cof_phonecheck compares the number dialled on the mobile phone.</summary>
[Hide]
public sealed class PhoneDialCheck : MapEntity
{
	[Property] public string Number { get; set; }
	[Property] public float Radius { get; set; }

	internal bool InRange( PlayerController player ) => CanTrigger && player.IsValid() &&
		(Radius <= 0 || (player.WorldPosition - WorldPosition).LengthSquared <= Radius * Radius);

	internal void Dial( PlayerController player )
	{
		if ( Networking.IsHost && InRange( player ) )
			Fire( OnTrigger, player.GameObject );
	}
}
