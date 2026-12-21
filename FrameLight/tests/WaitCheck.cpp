// Console test. Link the same Windows libraries as the standalone reader.
#define main unusedReaderMain
#include "../reader/main.cpp"
#undef main
#include <cstdio>
int main() {
    if(nextWait(1010,1000,0)!=75 || nextWait(1100,1000,1040)!=200 ||
       nextWait(1210,1000,1010)!=75 || nextWait(1350,1000,1010)!=55 ||
       nextWait(1710,1000,1010)!=32 || nextWait(3410,1000,1010)!=32 ||
       nextWait(3510,1000,1010)!=200 || nextWait(5000,1000,0)!=200) return 1;
    for(int age=0;age<=5000;++age) {
        const DWORD n=nextWait(2000+age,1000,2000);
        if(n<32 || n>200 || (age>2400 && n!=200)) return 2;
    }
    std::puts("startup, fresh, late, stalled and bounded waits OK");
    if(nextWait(1180,1000,1000,60,true)!=119 ||
       nextWait(1180,1000,1000,180,true)!=99 ||
       nextWait(1260,1000,1000,60,true)!=95 ||
       nextWait(1260,1000,1000,60,false)!=55 ||
       nextWait(1700,1000,1000,60,true)!=32) return 8;
    Page page{};
    page.activation=1;
    pm::Handle event(CreateEventW(nullptr,FALSE,FALSE,nullptr));
    Relay relay{page,1,1,event.value,nullptr};
    auto notified=[&]{return WaitForSingleObject(event.value,0)==WAIT_OBJECT_0;};
    Snapshot sample{1000,60,58,false};
    relay.publish(1210,1,sample);
    if(!notified() || relay.needsPublish(1999) || !relay.needsPublish(2000)) return 3;
    relay.publish(2000,1,sample);
    if(!relay.stale || !notified() || relay.needsPublish(2010)) return 4;
    relay.publish(3000,1,sample);
    if(notified()) return 5;
    sample.time=3030;
    relay.publish(3120,1,sample);
    if(relay.stale || !notified()) return 6;
    sample.time=3150;
    relay.publish(3350,1,sample);
    if(notified()) return 7;
    std::puts("stale edge, quiet heartbeat and same-value recovery OK");
}
