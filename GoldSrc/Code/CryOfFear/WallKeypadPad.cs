namespace GoldSrc.CryOfFear;

[Hide]
public sealed class WallKeypadPad : NumberPad
{
	internal WallKeypad Keypad { get; set; }
	internal PlayerController Player { get; set; }

	protected override int MaxLength => 4;
	protected override string Heading => "Electrical door";
	protected override string Placeholder => "Four-digit code";
	protected override string SubmitLabel => "Enter";
	protected override string Note => Keypad.CodeNote;
	protected override bool CanStayOpen => Keypad.IsValid() && Keypad.CanUse( Player );

	protected override void SendNumber( string number ) => Keypad.Submit( Player, number );
	protected override void PlayDigit( char digit ) => Keypad.PlayDigit();
}
