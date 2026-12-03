using System;
using System.Collections;
using System.Collections.Generic;

namespace Conquest
{
    // Each committed snapshot shares unchanged battle pages. Only the next
    // transition can write its private pages; historical records never mutate.
    internal sealed class BattleHistory : IEnumerable<InstallationBattle>
    {
        private const int PageSize=64;
        private readonly List<InstallationBattle[]> pages=new List<InstallationBattle[]>();
        private readonly HashSet<int> owned=new HashSet<int>();
        public int Count {get;private set;}
        public BattleHistory Copy()
        {
            var next=new BattleHistory();next.Count=Count;
            foreach(var page in pages)next.pages.Add(page);
            return next;
        }
        private void Own(int page)
        {
            if(owned.Contains(page))return;
            pages[page]=(InstallationBattle[])pages[page].Clone();
            owned.Add(page);
        }
        public InstallationBattle this[int index]
        {
            get
            {
                if(index<0||index>=Count)throw new InvalidOperationException("Battle history index");
                return pages[index/PageSize][index%PageSize];
            }
            set
            {
                if(index<0||index>=Count)throw new InvalidOperationException("Battle history index");
                int page=index/PageSize;Own(page);pages[page][index%PageSize]=value;
            }
        }
        public void Add(InstallationBattle value)
        {
            int page=Count/PageSize;
            if(page==pages.Count){pages.Add(new InstallationBattle[PageSize]);owned.Add(page);}
            else Own(page);
            pages[page][Count%PageSize]=value;Count++;
        }
        public IEnumerator<InstallationBattle> GetEnumerator()
        {for(int i=0;i<Count;i++)yield return this[i];}
        IEnumerator IEnumerable.GetEnumerator(){return GetEnumerator();}
    }
}
