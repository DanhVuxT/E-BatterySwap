import test from 'node:test';import assert from 'node:assert/strict';import {EventQueue} from '../js/events.js';

test('receipt từ chối giữ nguyên event để đối soát và retry',async()=>{let attempts=0;const seen=[];const api={events:async event=>{seen.push(event);attempts++;return {status:attempts===1?207:202,data:[{status:attempts===1?409:202,error:attempts===1?'Conflict':null}]}}};const queue=new EventQueue(api,()=>{}),event={eventIdentifier:'same-id',eventType:'DOOR_STATE'};queue.add(event);await assert.rejects(queue.flush(),/Conflict/);assert.equal(queue.items.length,1);await queue.flush();assert.equal(queue.items.length,0);assert.strictEqual(seen[0],seen[1])});
test('nhiều lần flush đồng thời chỉ gửi mỗi event một lần và đúng thứ tự',async()=>{const seen=[],api={events:async event=>{await new Promise(resolve=>setTimeout(resolve,5));seen.push(event.eventIdentifier);return {data:[{status:202}]}}},queue=new EventQueue(api,()=>{});queue.add({eventIdentifier:'a',eventType:'DOOR_STATE'});queue.add({eventIdentifier:'b',eventType:'LOCK_STATE'});await Promise.all([queue.flush(),queue.flush()]);assert.deepEqual(seen,['a','b']);assert.equal(queue.items.length,0)});
test('lỗi mạng thử lại cùng event tối đa ba lần; 401 dừng ngay',async()=>{
  let calls=0;
  const event={eventIdentifier:'retry-id',eventType:'FAULT'};
  const queue=new EventQueue({events:async input=>{assert.strictEqual(input,event);calls++;if(calls<3)throw Error('Network');return {data:[{status:202}]}}},()=>{});
  queue.add(event);
  await queue.flush();
  assert.equal(calls,3);
  const unauthorized=new EventQueue({events:async()=>{calls++;throw Object.assign(Error('Unauthorized'),{status:401})}},()=>{});
  unauthorized.add(event);
  await assert.rejects(unauthorized.flush(),/Unauthorized/);
  assert.equal(calls,4);
  assert.equal(unauthorized.items.length,1);
});
