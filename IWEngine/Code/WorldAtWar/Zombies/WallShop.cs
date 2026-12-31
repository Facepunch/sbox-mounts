namespace IWEngine.WorldAtWar;

/// <summary>Sells a gun, grenades or a knife by its outline on a wall. The thing itself shows up once someone has bought it.</summary>
[Hide]
public sealed class WallShop : Component, IShop
{
	const float ShowTime = 1, ComesFrom = 8;

	internal WallPlan Plan { get; set; }
	internal GameObject Part { get; set; }

	bool _shown;
	TimeSince _since;

	static ZombiesMode Mode => ZombiesMode.Current;

	string IShop.Id => Plan?.Id;
	IEnumerable<Vector3> IShop.Counters => Plan is null ? [] : [Plan.Counter];
	(string Title, int Cost, string Problem)? IShop.Offer( PlayerController player ) => Mode?.OfferWare( player, Plan.Ware, Plan.Cost );
	bool IShop.Sell( PlayerController player )
	{
		if ( Mode?.SellWare( player, Plan.Ware ) != true ) return false;
		Mode.Open( Plan.Id );
		return true;
	}

	protected override void OnUpdate()
	{
		if ( !Part.IsValid() || Mode is not { } mode ) return;
		bool shown = mode.IsOpen( Plan.Id );
		if ( shown && !_shown ) _since = 0;
		_shown = shown;
		if ( Part.Enabled != shown ) Part.Enabled = shown;
		if ( !shown || _since > ShowTime * 2 ) return;
		// It comes out of the wall
		var way = (Plan.Show.At.Position - Plan.Counter).WithZ( 0 ).Normal;
		Part.WorldPosition = Plan.Show.At.Position + way * ComesFrom * (1 - Math.Clamp( _since / ShowTime, 0, 1 ));
	}
}
