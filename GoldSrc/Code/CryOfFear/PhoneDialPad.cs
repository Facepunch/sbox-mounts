namespace GoldSrc.CryOfFear;

[Hide]
public sealed class PhoneDialPad : NumberPad
{
	internal const int MaxDigits = 12;

	internal MobilePhone Phone { get; set; }
	protected override int MaxLength => MaxDigits;
	protected override string Heading => "Mobile Phone";
	protected override string Placeholder => "Phone number";
	protected override string SubmitLabel => "Call";
	protected override string Note => Phone.DialNote;
	protected override bool CanStayOpen => Phone.IsValid() && Phone.IsActive && !Phone.BatteryDead && !Phone.CallInProgress;

	protected override void SendNumber( string number ) => Phone.SubmitDial( number );
	protected override void PlayDigit( char digit ) => Phone.PlayDialDigit( digit );

	protected override void Close()
	{
		if ( Phone.IsValid() ) Phone.CloseDialPad();
		else base.Close();
	}
}
