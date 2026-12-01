using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Hide]
public sealed class BrutalGruntCorpse : NpcCorpse
{
	[Property] public BrutalGrunt.Armament Firearm { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnDropped ) )] public bool Dropped { get; set; }

	internal override void HandleEvent( int id )
	{
		if ( id == 11 && !Dropped ) Dropped = BrutalGrunt.DropFirearm( Renderer, Firearm );
	}

	void OnDropped( bool before, bool after ) => SetBody();
	internal override void SetBody()
	{
		if ( Dropped && Renderer?.Model.IsValid() == true ) Renderer.SetBodyGroup( "weapon", 0 );
	}
}
