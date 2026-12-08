using Sandbox;
using Sandbox.Animation;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record RequestGestureSetup( string Mesh, string Draw, string Begin, string End, float DrawSpeed, float Speed, float Variation, string[] Lines ) : WeaponSetup
{
	internal sealed record PetitionData( string WritingSound, int Capacity );
	internal sealed record CanData( Vector2 Amount, string SingleCoin, string MultipleCoins );
	public CanData Can { get; init; }
	public float? AskTime { get; init; }
	public Vector3 Offset { get; init; }
	public float Reach { get; init; }
	public float Radius { get; init; }
	public Vector2? PhotoEndDelay { get; init; }
	public PetitionData Petition { get; init; }

	public override Weapon Create( GameObject root, string mount )
	{
		float Seconds( string clip ) => Clip.Load( $"mount://{mount}/{Mesh}/{clip}.anim" ).Duration;
		Weapon.SpeechLine Speech( string path ) => LoadSpeech( mount, path );
		float endDuration = End is null ? 0 : Seconds( End ) / Speed;
		RequestGesture weapon;
		if ( Petition is { } data )
		{
			var board = root.AddComponent<PetitionClipboard>();
			var clip = Clip.Load( $"mount://{mount}/{Mesh}/GetSignature.anim" );
			board.SignTime = Weapon.FireTweenDuration + clip.Duration / Speed;
			board.WriteTime = Weapon.FireTweenDuration + Base.AnimationNotify.TimeOf( clip, "Notify_PetitionSigned" ) / Speed;
			board.Capacity = data.Capacity;
			board.Writing = GameResource.Load<SoundEvent>( $"mount://{mount}/{data.WritingSound}" );
			board.Thanks = Speech( "DudeDialog/dude_thanks2" );
			weapon = board;
		}
		else if ( PhotoEndDelay is Vector2 delay )
		{
			var photo = root.AddComponent<LostDogPhoto>();
			photo.EndDelay = delay;
			photo.AskTime = AskTime.Value;
			photo.ReactionPaths = new[] { 1, 2, 3, 4, 5, 7, 9, 6, 8 }.Select( i => $"mount://{mount}/sounds/PL-Dialog/MondayA/Dude-DogReaction{i}.vsnd" ).ToArray();
			weapon = photo;
		}
		else if ( Can is { } can )
		{
			var collection = root.AddComponent<DonationCan>();
			collection.Amount = can.Amount;
			collection.LowerDuration = endDuration;
			collection.SingleCoin = GameResource.Load<SoundEvent>( $"mount://{mount}/{can.SingleCoin}" );
			collection.MultipleCoins = GameResource.Load<SoundEvent>( $"mount://{mount}/{can.MultipleCoins}" );
			collection.Thanks = new[] { "Dude-5WhatTheHell", "Dude-5StillNextToNothing", "Dude-5ThanksALotCheapskate",
				"Dude-5AnotherStingyDonation", "CoreyDude-2HeyEinstein", "CoreyDude-2PlanIsntWorkingAce", "CoreyDude-2NotGettingThrough" }
				.Select( name => Speech( $"PL-Dialog/WednesdayA/{name}" ) ).ToArray();
			weapon = collection;
		}
		else weapon = root.AddComponent<RequestGesture>();
		if ( weapon is BystanderRequest request )
		{
			string[] replies = request is LostDogPhoto
				? ["wm_christ", "wm_shit", "wm_holyshit", "wm_thehorror", "wm_itshorrible", "wm_sweetlordno", "wm_ghasp"]
				: ["wm_signpetition", "wm_imsorry", "wm_dontsignpetition", "wm_buzzoffcreep"];
			if ( request is PetitionClipboard or DonationCan )
				request.RefusalReactions = [Speech( "DudeDialog/dude_shit" ), Speech( "DudeDialog/dude_youvegottabekid" )];
			request.Replies = replies.Select( name => Speech( $"WMaleDialog/{name}" ) ).ToArray();
			var handsWeapon = GameObject.GetPrefab( $"mount://{mount}/entities/weapons/Inventory/HandsWeapon.prefab" );
			if ( request is PetitionClipboard clipboard ) clipboard.HandsWeapon = handsWeapon;
			var hands = handsWeapon.GetComponent<Hands>();
			request.HandPrefab = hands.ViewModelPrefab;
			request.HandOffset = hands.ViewOffset;
			request.Finger = hands.SingleGesture;
			request.Insult = hands.Insult;
			request.FireOffset = Offset.WithY( -Offset.y ) * Units.InchesPerUnit;
			request.Reach = Reach * Units.InchesPerUnit;
			request.AskRadius = Radius * Units.InchesPerUnit;
		}
		weapon.UsesAmmo = false;
		weapon.DeployTime = Seconds( Draw ) / DrawSpeed;
		weapon.GestureDuration = Seconds( Begin ) / Speed + endDuration;
		weapon.PrimaryDelay = AskTime is float time ? time + Weapon.FireTweenDuration + endDuration : 0;
		weapon.SpeedVariation = Variation / Speed;
		weapon.Lines = Lines.Select( Speech ).ToArray();
		return weapon;
	}
}
