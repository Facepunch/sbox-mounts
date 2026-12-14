namespace Quake.Mods.Mg3;

[Hide]
public sealed class Lore : Component
{
	[Property] public Collider Field { get; set; }
	[Property] public CenterMessage Display { get; set; }
	[Property] public string Message { get; set; }
	[Property] public string Completed { get; set; }
	[Property] public int Rune { get; set; }
	[Property] public int HideFlags { get; set; }
	[Property] public RuneProgress Progress { get; set; }

	protected override void OnStart()
	{
		if ( Networking.IsHost && Progress.IsValid() && (Progress.Collected & HideFlags) != 0 ) GameObject.Destroy();
	}

	protected override void OnFixedUpdate()
	{
		if ( Application.IsHeadless || !Display.IsValid() || !Display.Ready || !Field.IsValid() ) return;
		foreach ( var other in Field.Touching )
		{
			if ( !other.IsValid() || other.GetComponentInParent<PlayerController>() is not { IsProxy: false } ) continue;
			Display.Show( Completed is not null && Progress.IsValid() && (Progress.AtEntry & Rune) != 0 ? Completed : Message );
			return;
		}
	}
}
