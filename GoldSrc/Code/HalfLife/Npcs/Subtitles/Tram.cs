namespace GoldSrc.HalfLife;

internal static partial class VoiceCaptions
{
	static (string Text, float Duration) Tram( string clip ) => clip switch
	{
		"c0a0_tr_arrive" => ("Now arriving at Sector C test labs and control facilities.", 5.486f),
		"c0a0_tr_dest" => ("This train is inbound from Level 3 dormitories to Sector C test labs and control facilities. If your intended destination is a high-security area beyond Sector C, you will need to return to the Central Transit Hub in Area 9 and board a high-security train. If you have not yet submitted your identity to the Retinal Clearance System, you must Report to Black Mesa Personnel for processing before you will be permitted into the High Security Branch of the transit system.", 38.227f),
		"c0a0_tr_emerg" => ("Please keep your limbs inside the train at all times. Do not attempt to open the doors until the train has come to a complete halt at the station platform. In the event of an emergency, passengers are to remain seated and to wait further instruction. If it is necessary to exit the train, disabled personnel should be evacuated first. Please stay away from electrified rails and proceed to an emergency station until assistance arrives.", 34.134f),
		"c0a0_tr_exit" => ("Please stand back from the automated door and wait for the security officer to verify your identity. Before exiting the train, be sure to check your area for personal belongings. Thank you and have a very safe and productive day.", 17.119f),
		"c0a0_tr_gmorn" => ("Good morning and welcome to the Black Mesa Transit System. This automated train is provided for the security and convenience of the Black Mesa Research Facility personnel.", 11.614f),
		"c0a0_tr_haz" => ("A reminder to all Black Mesa personnel, regular radiation and biohazard screenings are a requirement of continued employment in the Black Mesa research facility. Missing a scheduled urinalysis or radiation checkup is grounds for immediate termination. If you feel you have been exposed to radioactive or other hazardous materials in the course of your duties. Contact your radiation safety officer immediately. Work safe. Work smart. Your future depends on it.", 36.299f),
		"c0a0_tr_jobs" => ("Do you have a friend or relative who would make a valuable addition to the Black Mesa team? Immediate openings are available in the areas of materials handling and low clearance security. Please contact Black Mesa personnel for further information. If you have an associate with the background in the areas of theoretical physics, biotechnology, or other high-tech disciplines, please contact our Civilian Recruitment Division. The Black Mesa Research Facility is an equal opportunity employer.", 37.032f),
		"c0a0_tr_noeat" => ("Due to the high toxicity of material routinely handled in the Black Mesa compound, no smoking, eating or drinking are permitted within the Black Mesa transit system.", 12.055f),
		"c0a0_tr_time" => ("The time is 8:47 a.m. Current topside temperature is 93 degrees, with an estimated high of 105. The Black Mesa compound is maintained at a pleasant 68 degrees at all times.", 21.039f),
		"c0a0_tr_tourn" => ("A reminder that the Black Mesa Hazard Course Decathlon will commence this evening at 1900 hours in the Level 3 facility. The semi-finals for high-security personnel will be announced in a separate secure access transmission. Remember, more lives than your own may depend on your fitness.", 24.545f),
		_ => default
	};
}
