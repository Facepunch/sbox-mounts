namespace Quake.Mods.Mg3;

[Hide]
public sealed class RuneRelay : Component
{
	[Property] public RuneProgress Progress { get; set; }
	[Property] public int Mask { get; set; }
	[Property] public int RequiredCampaignFlags { get; set; }
	[Property] public int ExcludedCampaignFlags { get; set; }
	[Property] public bool CheckCampaignFlags { get; set; }
	[Property] public int Minimum { get; set; }
	[Property] public Doo Output { get; set; }
	private GameObject activator;
	private TimeUntil fireAt;
	private bool pending;

	public void Activate( GameObject user )
	{
		if ( !Networking.IsHost || !Progress.IsValid() ) return;
		int flags = Progress.Collected;
		if ( CheckCampaignFlags )
		{
			if ( (flags & RequiredCampaignFlags) == RequiredCampaignFlags && (flags & ExcludedCampaignFlags) == 0 ) Fire( user );
			return;
		}
		flags &= 15;
		if ( Minimum != 0 )
		{
			if ( System.Numerics.BitOperations.PopCount( (uint)flags ) >= Minimum ) Fire( user );
			return;
		}
		if ( (flags & Mask) != Mask ) return;
		pending = true;
		activator = user;
		fireAt = 0.1f;
	}

	protected override void OnFixedUpdate()
	{
		if ( !pending || fireAt > 0 ) return;
		pending = false;
		Fire( activator );
	}

	private void Fire( GameObject user ) => this.RunDoo( Output, c => c.SetArgument( "user", user ) );
}
