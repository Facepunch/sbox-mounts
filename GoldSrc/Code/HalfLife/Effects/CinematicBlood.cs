using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class CinematicBlood : MapEntity
{
	int _burstsLeft = 22;
	TimeUntil? _next;

	public override void Trigger( GameObject activator = null )
	{
		if ( CanTrigger && Networking.IsHost ) _next = 0;
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );

	protected override void OnUpdate()
	{
		if ( _next is not { } next || next > 0 ) return;
		_next = 0.1f;
		if ( Game.Random.Float() < 0.7f )
			BloodEffects.Spray( Npc.BloodColor.Red, WorldPosition, 10 );
		else
		{
			var aim = new Vector3( Game.Random.Float( -1, 1 ), Game.Random.Float( -1, 1 ), Game.Random.Float() );
			BloodEffects.Stream( (int)Npc.BloodColor.Red, WorldPosition, aim, Game.Random.Int( 50, 150 ) );
		}

		if ( Game.Random.Float() < 0.75f )
		{
			var spread = WorldRotation.Right * Game.Random.Float( -0.6f, 0.6f ) + WorldRotation.Forward * Game.Random.Float( -0.6f, 0.6f );
			var hit = Scene.Trace.Ray( WorldPosition + Vector3.Up * 64, WorldPosition + (Vector3.Down + spread) * 256 )
				.WithoutTags( "npc", "player", "playercontroller", "trigger" ).Run();
			if ( hit.Hit ) BloodEffects.Decal( Npc.BloodColor.Red, hit.EndPosition, hit.Normal, Game.Random.Int( 1, 6 ) );
		}
		if ( --_burstsLeft == 0 ) GameObject.Destroy();
	}
}
