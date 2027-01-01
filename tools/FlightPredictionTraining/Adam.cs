using static Win_AirMap.Services.FlightNetwork;

internal sealed class Adam(float[] weights)
{
    private readonly float[] gradient=new float[Count], first=new float[Count], second=new float[Count];
    private int steps, batch;

    internal void Accumulate(ReadOnlySpan<float> x, ReadOnlySpan<float> h, ReadOnlySpan<float> y)
    {
        Span<float> dh=stackalloc float[Hidden];
        dh.Clear();
        int k=OutputStart;
        for(int j=0;j<Outputs;j++)
        {
            float g=Math.Clamp(y[j],-.35f,.35f);
            gradient[k++]+=g;
            for(int i=0;i<Hidden;i++)
            {
                dh[i]+=weights[k]*g;
                gradient[k++]+=g*h[i];
            }
        }
        k=0;
        for(int i=0;i<Hidden;i++)
        {
            float d=1-Math.Abs(h[i]);
            float g=dh[i]*d*d;
            gradient[k++]+=g;
            for(int j=0;j<Inputs;j++) gradient[k++]+=x[j]*g;
        }
        if(++batch==256) Step();
    }

    internal void Step()
    {
        if(batch==0) return;
        batch=0;
        float rate=.003f/MathF.Sqrt(1+steps++/5000f);
        for(int i=0;i<Count;i++)
        {
            float g=gradient[i]/256;
            first[i]=.9f*first[i]+.1f*g;
            second[i]=.999f*second[i]+.001f*g*g;
            weights[i]-=rate*first[i]/(MathF.Sqrt(second[i])+1e-7f);
            gradient[i]=0;
        }
    }
}
