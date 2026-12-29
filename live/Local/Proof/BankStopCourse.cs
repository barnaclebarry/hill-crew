using System;

namespace HillCrew.Local
{
    // The disposable cabin trial recorded both the approach and abrupt stop
    // in six slow advances. Relative to the Host spawn, south is -Z.
    public sealed class BankStopCourse
    {
        public const float StartX=-1059.582f, StartY=162.076f, StartZ=-433.440f;
        public int Pulses { get; private set; }
        public bool Cut { get; private set; }
        public float South { get; private set; }
        public float Peak { get; private set; }
        public float Offset { get; private set; }
        private long last,started;
        private float previous;
        private long candidate,observed,settled;
        public bool ParkRequested { get; private set; }
        public bool KeySeen { get; private set; }
        public bool Latched { get; private set; }
        public bool Failed { get; private set; }
        public long HeldMs => settled==0 ? 0 : observed-settled;

        // A mobile stop on the slope can roll out of the surveyed strip before
        // the rider finishes getting up. Only park AFTER a physical release.
        private bool Inside(float south,float offset,float speed) =>
            Cut && Pulses is >=1 and <=4 && Peak is >=3 and <=6.5f &&
            south is >=22.6f and <=24.65f && Math.Abs(offset)<=.70f && speed is >=0 and <=2;

        public bool Park(long now,bool press,bool free,float south,float offset,float speed)
        {
            if (!free || ParkRequested || candidate==0 || now<candidate || now-candidate>225 ||
                now-started>12000 || !Inside(south,offset,speed)) return false;
            if (press) ParkRequested=true;
            return true;
        }

        public void Observe(long now,bool released,bool neutral,bool key,bool latch,float lever,
            float south,float offset,float speed)
        {
            bool safe=released && neutral && Inside(south,offset,speed) && lever is >=0 and <=1;
            if (!ParkRequested)
            {
                candidate=safe && !key && !latch && lever<.05f ? now : 0;
                observed=now;
                return;
            }
            if (!safe || now<observed || now-observed>225 || (Latched && !latch) ||
                (key && settled>0) || (latch && !KeySeen && !key)) Failed=true;
            observed=now;
            if (key) KeySeen=true;
            if (KeySeen && latch && lever>=.5f) Latched=true;
            if (Failed || !Latched || key || !latch || lever<.5f || speed>.12f) settled=0;
            else if (settled==0) settled=now;
        }

        public static float Rise(float s)
        {
            if (s<=8.45f) return -.59f*s/8.45f;
            if (s<=13.67f) return -.59f+.27f*(s-8.45f)/5.22f;
            if (s<=17.76f) return -.32f+.49f*(s-13.67f)/4.09f;
            if (s<=20.91f) return .17f+.35f*(s-17.76f)/3.15f;
            return .52f+.30f*(s-20.91f)/2.47f;
        }

        public bool Sample(long time,bool supported,float x,float y,float z,float forwardX,float forwardZ,
            float speed,float backing)
        {
            float south=StartZ-z;
            float offset=x-StartX-.02f*south;
            bool valid=supported && time>0 && time>=last && south>=-.10f && south<23.65f &&
                Math.Abs(y-StartY-Rise(south))<=.46f && Math.Abs(offset)<=.70f &&
                Math.Abs(forwardX)<=.12f && forwardZ>=.962f && forwardZ<=1.001f &&
                speed>=0 && speed<=6.5f && backing>=-.10f && backing<=speed+.01f;
            if (Pulses==0)
                valid=valid && Math.Abs(south)<.10f && Math.Abs(offset)<.10f &&
                    Math.Abs(y-StartY)<.14f && Math.Abs(forwardX+.024f)<.02f && speed<=.1f;
            else if (!valid || time-last>225 || time-started>12000 || south<South-.12f ||
                     south-South>.15f+(time-last)*.0066f || previous-speed>=1.0f ||
                     (south>=22.5f && speed<.5f)) Cut=true;
            last=valid ? time : 0;
            if (!valid || Cut) return false;
            South=south;
            Offset=offset;
            Peak=Math.Max(Peak,speed);
            previous=speed;
            return true;
        }

        // Gating and early key-up only. No write to the vehicle or rider.
        public bool Allow(long now,bool press)
        {
            if (Cut || last==0 || now<last || now-last>225 || (Pulses>0 && now-started>12000) ||
                (press && (Pulses>=4 || South>=21.5f)) || (!press && Pulses==0))
            {
                Cut=true;
                return false;
            }
            if (press)
            {
                Pulses++;
                if (Pulses==1) started=now;
            }
            return true;
        }
    }
}
