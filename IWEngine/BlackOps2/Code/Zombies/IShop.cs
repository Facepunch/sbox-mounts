namespace BlackOps2;

/// <summary>Something in the world that players can spend points on.</summary>
interface IShop
{
	/// <summary>Where someone has to stand to buy from it.</summary>
	IEnumerable<Vector3> Counters { get; }

	/// <summary>What a player can get here, for how much, and why not.</summary>
	(string Title, int Cost, string Problem)? Offer( PlayerController player );

	/// <summary>What pressing the button does, such as "for" a perk or "to" open a door.</summary>
	string Verb => "for";

	/// <summary>How to use the button.</summary>
	string Press => "Press ";

	/// <summary>Nobody gets told that there's something here.</summary>
	bool IsSecret => false;

	void Buy( PlayerController player );
}
