using System;

namespace VK_UI3.Views.ModalsPages
{
    public class ArgsSeconds : EventArgs
    {
        public ArgsSeconds(int mssecond)
        {
            this.mssecond = mssecond;
        }

        public int mssecond { get; set; }
    }
}
