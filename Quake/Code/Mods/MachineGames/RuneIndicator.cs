namespace Quake.Mods.MachineGames;

[Hide]
public sealed class RuneIndicator : Component
{
	[Property] public RuneProgress Progress { get; set; }
	[Property] public ModelRenderer Visual { get; set; }
	[Property] public int Mask { get; set; }
	[Property] public bool StartsLit { get; set; }
	[Property] public Doo OnLit { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( Apply ) )] private bool Lit { get; set; }

	protected override async void OnStart()
	{
		if ( Networking.IsHost ) Lit = StartsLit || (Progress.IsValid() && (Progress.AtEntry & Mask) != 0);
		Apply( false, Lit );
		if ( !Networking.IsHost || !Lit ) return;
		await GameTask.DelaySeconds( 0.2f );
		if ( this.IsValid() ) this.RunDoo( OnLit );
	}

	public void Light()
	{
		if ( !Networking.IsHost ) return;
		Lit = true;
		this.RunDoo( OnLit );
	}

	private void Apply( bool previous, bool current )
	{
		if ( Visual.IsValid() ) Visual.Tint = Color.White.WithAlpha( current ? 1 : 0.2f );
	}
}
