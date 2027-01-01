namespace IWEngine.WorldAtWar;

/// <summary>Something in the world that players can spend points on, or just use.</summary>
interface IShop
{
	/// <summary>The same on every machine.</summary>
	string Id { get; }

	/// <summary>Where someone has to stand to buy from it.</summary>
	IEnumerable<Vector3> Counters { get; }

	/// <summary>What a player can get here, for how much, and why not. Null when there is nothing.</summary>
	(string Title, int Cost, string Problem)? Offer( PlayerController player );

	/// <summary>What pressing the button does, such as "for" a perk or "to" open a door.</summary>
	string Verb => "for";

	/// <summary>Nothing on the screen tells about it.</summary>
	bool IsHidden => false;

	/// <summary>How to use the button.</summary>
	string Press => "Press ";

	/// <summary>Hand it over, on the host. The points are taken once this says that it worked.</summary>
	bool Sell( PlayerController player );
}
