namespace GoldSrc.HalfLife;

internal static partial class VoiceCaptions
{
	static (string Text, float Duration) GMan( string clip ) => clip switch
	{
		"gman_choose1" => ("Time to choose.", 1.802f),
		"gman_choose2" => ("It's time to choose.", 1.590f),
		"gman_nasty" => ("The border world, Xen, is in our control for the time being, thanks to you. Quite a nasty piece of work you managed over there. I am impressed.", 12.698f),
		"gman_noreg" => ("No regrets, Mr Freeman.", 2.674f),
		"gman_noregret" => ("Well, it looks like we won't be working together, no regrets, Mr. Freeman. But there are a few survivors of your personal holocaust who would like the chance to meet the man responsible for the total annihilation of their race.", 20.072f),
		"gman_nowork" => ("Well, it looks like we won't be working together.", 3.354f),
		"gman_offer" => ("Gordon Freeman in the flesh. Or rather, in the hazard suit. I took the liberty of relieving you of your weapons. Most of them were government property. As for the suit. I think you've earned it. The border world, Xen, is in our control for the time being, thanks to you. Quite a nasty piece of work you managed over there. I am impressed. That's why I'm here, Mr. Freeman. I have recommended your services to my employers, and they have authorized me to offer you a job. They agree with me that you have limitless potential. You've proved yourself a decisive man, so I don't expect you'll have any trouble deciding what to do. If you're interested, just step into the portal and I will take that as a yes. Otherwise, well, I can offer you a battle you have no chance of winning, rather an anti-climax after what you've just survived.", 77.018f),
		"gman_otherwise" => ("Otherwise, well, I can offer you a battle you have no chance of winning, rather an anticlimax after what you've just survived.", 13.214f),
		"gman_potential" => ("That's why I'm here, Mr. Freeman. I have recommended your services to my... employers. And they have authorized me to offer you a job. They agree with me that you have limitless potential.", 20.117f),
		"gman_stepin" => ("You've proved yourself a decisive man, so I don't expect you'll have any trouble deciding what to do. If you're interested, just step into the portal and I will take that as a yes.", 13.499f),
		"gman_suit" => ("Gordon Freeman in the flesh. Or rather, in the hazard suit. I took the liberty of relieving you of your weapons. Most of them were government property. As for the suit, I think you've earned it.", 16.507f),
		"gman_wise" => ("Wisely done, Mr. Freeman. I will see you up ahead.", 5.106f),
		_ => default
	};
}
