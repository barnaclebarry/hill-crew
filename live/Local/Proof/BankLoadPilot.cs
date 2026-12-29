using System;

namespace HillCrew.Local
{
    // A single press on the cabin's gentle southbound reverse. FieldCheck
    // still imposes its normal 2 s maximum, gameplay and release guards.
    public sealed class BankLoadPilot
    {
        public bool Pressed { get; private set; }
        public bool Cut { get; private set; }
        public bool Ready { get; private set; }
        public float Peak { get; private set; }
        private long last,started;
        private float distance;

        public void Sample(long now,bool supported,float south,float east,float height,
            float frontX,float frontZ,float speed,float reverse)
        {
            Ready=supported && now>0 && now>=last && south>=-.10f && south<.45f &&
                Math.Abs(east)<.12f && Math.Abs(height)<.18f && Math.Abs(frontX+.024f)<.035f &&
                frontZ>=.97f && frontZ<=1.001f && reverse>=-.10f && reverse<=speed+.01f &&
                speed>=0 && speed<1.06f;
            if (!Pressed) Ready=Ready && south<.10f && speed<.10f;
            else
            {
                if (speed>Peak && speed<10) Peak=speed;
                if (!Ready || now-last>225 || south-distance<-.04f ||
                    south-distance>.08f+(now-last)*.0017f || now-started>=1850) Cut=true;
            }
            last=now;
            distance=south;
        }

        public bool Allow(long now,bool press)
        {
            if (!Ready || Cut || last<=0 || now<last || now-last>225 ||
                press==Pressed || (Pressed && now-started>=1850))
            {
                Cut=true;
                return false;
            }
            if (press) { Pressed=true; started=now; }
            return true;
        }
    }
}
