namespace GoldSrc.HalfLife;

[Title( "Rat" ), Category( "Half-Life" )]
[Alias( "GoldSrc.HalfLifeRat" )]
[NpcDefinition( "monster_rat", "bigrat", MonsterClass.Insect, 8, 5, 8, 55, Gibs = GibSet.Alien, Blood = BloodColor.Red )]
public sealed class Rat : Npc
{
	float? _alertYaw;
	Maps.PathNode _corner;

	internal override void PlaceAtSpawn()
	{
		if ( GetComponent<Maps.Monster>() is { Target.Length: > 0 } actor && actor.Map.IsValid() )
			_corner = actor.Map.Find( actor.Target ) as Maps.PathNode;
	}

	internal override StudioSequence MovementSequence( float speed ) => speed > 1 ? Find( "walk2" ) : null;

	protected override void Think()
	{
		if ( AdvanceAction() ) return;
		if ( _corner.IsValid() && Find( "walk2" ) is { GroundSpeed: > 0 } walk && Movement.IsValid() )
		{
			if ( (_corner.WorldPosition - WorldPosition).WithZ( 0 ).Length <= Definition.Radius )
			{
				Movement.Stop();
				_corner = _corner.Next;
			}
			if ( _corner.IsValid() && !Movement.MoveTarget.HasValue )
				MoveToward( _corner.WorldPosition, Definition.Radius, walk.GroundSpeed / Definition.Speed );
		}
		if ( Movement?.MoveTarget.HasValue == true )
		{
			_alertYaw = null;
			return;
		}

		if ( Senses.Disturbance is { Kind: "world" or "player" or "combat" or "explosion" or Sandbox.Npcs.StimulusKinds.Gunshot } sound )
		{
			var direction = (sound.Position - WorldPosition).WithZ( 0 );
			if ( !direction.IsNearlyZero() ) _alertYaw = direction.EulerAngles.yaw;
		}

		if ( _alertYaw is not { } target ) return;
		var yaw = WorldRotation.Yaw();
		var remaining = Angles.NormalizeAngle( target - yaw );
		var step = 90 * Time.Delta;
		WorldRotation = Rotation.FromYaw( yaw + System.Math.Clamp( remaining, -step, step ) );
		if ( System.MathF.Abs( remaining ) <= step ) _alertYaw = null;
	}

	internal override void OnModelLoaded( ModelLoader loader ) => EyeHeight = loader.EyePosition.z;
}
