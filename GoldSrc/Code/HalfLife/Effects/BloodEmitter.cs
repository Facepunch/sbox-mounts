using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class BloodEmitter : MapEntity
{
	[Property] public Npc.BloodColor Blood { get; set; }
	[Property] public float Amount { get; set; }
	[Property] public Vector3 Direction { get; set; }
	[Property] public bool RandomDirection { get; set; }
	[Property] public bool Stream { get; set; }
	[Property] public bool AtPlayer { get; set; }
	[Property] public bool LeaveDecal { get; set; }

	internal static BloodEmitter Create( Entity entity )
	{
		var blood = MapBuilder.CreatePoint( entity ).AddComponent<BloodEmitter>();
		blood.Blood = entity.GetInt( "color" ) == 1 ? Npc.BloodColor.Yellow : Npc.BloodColor.Red;
		blood.Amount = entity.GetFloat( "amount" );
		blood.Direction = entity.MoveDirection;
		blood.RandomDirection = (entity.SpawnFlags & 1) != 0;
		blood.Stream = (entity.SpawnFlags & 2) != 0;
		blood.AtPlayer = (entity.SpawnFlags & 4) != 0;
		blood.LeaveDecal = (entity.SpawnFlags & 8) != 0;
		return blood;
	}

	public override void Trigger( GameObject activator = null )
	{
		if ( !CanTrigger || !Networking.IsHost ) return;
		PlayerController player = null;
		if ( AtPlayer )
		{
			player = activator.IsValid() ? activator.GetComponentInParent<PlayerController>() : null;
			if ( !player.IsValid() ) player = Scene.GetAllComponents<PlayerController>().FirstOrDefault();
		}

		Vector3 Position() => player.IsValid() ? player.EyePosition + Game.Random.VectorInCube( 10 ) : WorldPosition;
		Vector3 Aim() => RandomDirection ? new Vector3( Game.Random.Float( -1, 1 ), Game.Random.Float( -1, 1 ), Game.Random.Float() ) : Direction;
		var amount = (int)Amount.Clamp( 0, 255 );
		if ( Stream ) BloodEffects.Stream( Blood == Npc.BloodColor.Red ? 70 : (int)Blood, Position(), Aim(), amount );
		else if ( amount > 0 ) BloodEffects.Spray( Blood, Position(), amount );
		if ( !LeaveDecal ) return;
		var start = Position();
		var trace = Scene.Trace.Ray( start, start + Aim() * (Amount * 2) ).WithoutTags( "playercontroller", "player", "npc", "ragdoll", "trigger" ).Run();
		if ( trace.Hit ) BloodEffects.Decal( Blood, trace.EndPosition, trace.Normal, Game.Random.Int( 1, 6 ) );
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );
}
