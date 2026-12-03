using GoldSrc.HalfLife;

namespace GoldSrc.OpposingForce;

[Hide]
public sealed class DeadShockTrooper : NpcCorpse
{
	[Sync( SyncFlags.FromHost ), Change( nameof( DropChanged ) )] public bool Dropped { get; private set; }

	internal override void HandleEvent( int id )
	{
		if ( id == 11 && !Dropped )
			Dropped = ShockTrooper.DropRoach( Renderer, WorldPosition - Vector3.Up * ModelOriginHeight );
	}

	private void DropChanged( bool before, bool after ) => SetBody();

	internal override void SetBody()
	{
		if ( Dropped && Renderer.IsValid() && Renderer.Model.IsValid() ) Renderer.SetBodyGroup( "weapons", 1 );
	}
}
