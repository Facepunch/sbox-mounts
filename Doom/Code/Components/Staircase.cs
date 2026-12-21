namespace Doom;

public sealed class Staircase : Component
{
	[Property] public MovableSector[] Steps { get; set; } = [];

	internal bool Move( SectorMoves.Stairs stairs )
	{
		if ( Steps.Length == 0 || Steps.Any( step => !step.IsValid() || step.IsBusy ) ) return false;
		float height = Steps[0].FloorHeight;
		foreach ( var step in Steps )
		{
			height += stairs.Step;
			step.MoveStep( height, stairs.Speed );
		}
		return true;
	}
}
