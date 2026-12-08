import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdtemp, rm, writeFile, unlink } from 'node:fs/promises';
import path from 'node:path';
import os from 'node:os';
import { createOnDemandSession, takeSessionIntent } from '../desktop/on-demand.mjs';

async function fixture(t) {
  const home=await mkdtemp(path.join(os.tmpdir(),'envguard-on-demand-'));
  t.after(()=>rm(home,{recursive:true,force:true}));
  const f={home,log:[],failure:false,running:false,time:Date.now()};
  f.file=(name,data)=>writeFile(path.join(home,name),JSON.stringify(data));
  await f.file('on-demand.enabled',1);
  f.session=createOnDemandSession({home,now:()=>f.time,native:async({action})=>{
    f.log.push(action);
    if(action==='route-prepare')await f.file('route-session.json',{});
    if(action==='route-restore')await unlink(path.join(home,'route-session.json'));
    if(action==='presence')return {running:f.running};
    return {};
  },protect:async on=>{f.log.push(on?'protect':'unprotect');if(on && f.failure)throw new Error('test failure');}});
  return f;
}

test('sign-in stays idle, manual session prepares and restores in order without launching Desktop',async t=>{
  const f=await fixture(t);
  assert.equal(await f.session.startup(),true);
  assert.deepEqual(f.log,[]);
  await f.session.command({action:'begin-session'});
  assert.deepEqual(f.log,['route-prepare','protect','recheck']);f.log.length=0;
  await f.session.command({action:'end-session'});
  assert.deepEqual(f.log,['hold-desktop','stop','unprotect','route-restore']);
});

test('safe launch waits for both new results, opens once and never replays an expired intent',async t=>{
  const f=await fixture(t);
  await f.file('session-intent.json',{action:'safe',at:f.time});
  await f.session.tick();await f.session.tick();
  const fresh=new Date(f.time).toISOString();
  await f.file('status.json',{state:'ready',utc:fresh,lastExitUtc:fresh,lastDnsUtc:new Date(f.time-20000).toISOString()});
  await f.session.tick();assert.ok(!f.log.includes('safe-execute'));
  await f.file('status.json',{state:'ready',utc:fresh,lastExitUtc:fresh,lastDnsUtc:fresh});
  await f.session.tick();await f.session.tick();
  assert.equal(f.log.filter(x=>x==='safe-execute').length,1);
  await f.file('session-intent.json',{action:'safe',at:f.time-90001});
  assert.equal(await takeSessionIntent(f.home,f.time),null);
  await f.session.command({action:'safe-session'});f.time+=91000;await f.session.tick();
  assert.equal(f.log.filter(x=>x==='safe-execute').length,1);
});

test('failed network setup undoes changes and never starts Desktop',async t=>{
  const f=await fixture(t);f.failure=true;
  await assert.rejects(f.session.command({action:'safe-session'}),/test failure/);
  assert.deepEqual(f.log,['route-prepare','protect','hold-desktop','stop','unprotect','route-restore']);
  await assert.rejects(f.session.command({action:'safe-execute'}),/未知/);
});

test('opening the dashboard preserves the network; explicit session intents still work on cold start',async t=>{
  const f=await fixture(t);
  await f.session.startup();
  await f.session.tick();
  assert.deepEqual(f.log,[]);
  await f.file('session-intent.json',{action:'begin',at:f.time});
  await f.session.startup();
  assert.deepEqual(f.log,['route-prepare','protect','recheck']);
});

test('explicit begin prepares only and an automatic end requires that Desktop is gone',async t=>{
  const f=await fixture(t);
  await f.file('session-intent.json',{action:'begin',at:f.time});await f.session.tick();
  f.running=true;await f.file('session-intent.json',{action:'end',at:f.time});await f.session.tick();
  assert.ok(!f.log.includes('route-restore'));
  f.running=false;await f.file('session-intent.json',{action:'end',at:f.time});await f.session.tick();
  assert.ok(f.log.includes('route-restore'));assert.ok(!f.log.includes('safe-execute'));
});
