namespace Doom;

public sealed class PlaneMaterial : Component
{
	public sealed record Source( MovableSector Sector, float Floor, float Ceiling, string Material, int Special );
	[Property] public Source[] Neighbours { get; set; }
	[Property] public string OriginalPath { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnMaterialChanged ) )] public string Replacement { get; set; }
	internal string CurrentPath => Replacement ?? OriginalPath;

	internal Source ModelAt( float height, bool ceiling, bool oppositePlane )
	{
		if ( Neighbours is null ) return null;
		foreach ( var n in Neighbours )
		{
			var heights = n.Sector.IsValid() ? n.Sector.Heights : new SectorHeights( n.Floor, n.Ceiling );
			if ( (ceiling != oppositePlane ? heights.Ceiling : heights.Floor) == height )
				return n;
		}
		return null;
	}

	protected override void OnStart()
	{
		if ( Replacement is not null ) Apply();
	}

	private void OnMaterialChanged( string before, string after ) => Apply();

	private void Apply()
	{
		if ( Application.IsHeadless ) return;
		var material = Replacement is null ? null : Material.Load( Replacement );
		foreach ( var renderer in GetComponentsInChildren<ModelRenderer>() )
		{
			var slots = renderer.Materials;
			for ( int i = 0; i < slots.Count; i++ )
				if ( slots.GetOriginal( i )?.ResourcePath == OriginalPath ) slots.SetOverride( i, material );
		}
	}
}
