import {describe,it,expect,vi} from 'vitest';
import {recoverPendingSwaps,normalizedSwapBody} from './swapRecovery';
const body={vehicleId:7,stationId:3,returnedBatteryIds:[2,1]};
const record=JSON.stringify({key:'same-request',body});
describe('recover uncertain swap requests',()=>{
 it('finds a committed completed session without sending another POST and clears its pending key',async()=>{
  const session={swapSessionId:9,vehicleId:7,stationId:3,status:'Completed'},request=vi.fn().mockResolvedValue(session),store={getItemAsync:vi.fn().mockResolvedValue(record),deleteItemAsync:vi.fn()};
  const result=await recoverPendingSwaps(request,store,4,[7]);expect(result).toEqual({recovered:[session],pending:[]});expect(request).toHaveBeenCalledExactlyOnceWith('/api/swaps/by-request?key=same-request');expect(store.deleteItemAsync).toHaveBeenCalledWith('pending-swap-4-7');
 });
 it('keeps a request not found on the server for explicit retry, and does not mutate the server',async()=>{
  const request=vi.fn().mockRejectedValue({status:404}),store={getItemAsync:vi.fn().mockResolvedValue(record),deleteItemAsync:vi.fn()};
  const result=await recoverPendingSwaps(request,store,4,[7]);expect(result.pending[0].body.returnedBatteryIds).toEqual([2,1]);expect(store.deleteItemAsync).not.toHaveBeenCalled();expect(request.mock.calls[0]).toHaveLength(1);
 });
 it('keeps the persisted key if lookup is offline or the session does not match',async()=>{
  const store={getItemAsync:vi.fn().mockResolvedValue(record),deleteItemAsync:vi.fn()};
  await expect(recoverPendingSwaps(vi.fn().mockRejectedValue(new Error('offline')),store,4,[7])).rejects.toThrow('offline');
  await expect(recoverPendingSwaps(vi.fn().mockResolvedValue({vehicleId:999,stationId:3}),store,4,[7])).rejects.toThrow('không khớp');expect(store.deleteItemAsync).not.toHaveBeenCalled();
 });
 it('compares battery selections as an unordered set without changing the original selection',()=>{
  expect(normalizedSwapBody(body).returnedBatteryIds).toEqual([1,2]);expect(body.returnedBatteryIds).toEqual([2,1]);
 });
});
