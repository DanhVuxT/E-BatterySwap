import {describe,it,expect,vi,afterEach} from 'vitest';
import {apiClient,ApiError,terminalSwap,distanceKm,allPages,parseRetryAfter,pollingDelay} from './index';
afterEach(()=>vi.unstubAllGlobals());
describe('API integration contract',()=>{
  it('honors retry-after seconds/date without retrying a mutation',async()=>{
    const fetch=vi.fn().mockResolvedValue(new Response('{}',{status:429,headers:{'Retry-After':'8'}}));vi.stubGlobal('fetch',fetch);
    await expect(apiClient('',()=>null)('/api/swaps',{method:'POST'})).rejects.toMatchObject({status:429,retryAfterMs:8000});expect(fetch).toHaveBeenCalledTimes(1);
    expect(parseRetryAfter('Thu, 01 Jan 1970 00:00:10 GMT',5000)).toBe(5000);expect(parseRetryAfter('invalid')).toBeUndefined();
    expect(pollingDelay(new ApiError(429,undefined,undefined,8000),1,2000)).toBe(8000);
  });
  it('ignores a previous account response and only clears a matching unauthorized session',async()=>{
    let token='old';const unauthorized=vi.fn();
    vi.stubGlobal('fetch',vi.fn().mockImplementation(async()=>{token='new';return new Response('{}',{status:401});}));
    await expect(apiClient('',()=>token,unauthorized)('/api/swaps')).rejects.toMatchObject({name:'AbortError'});expect(unauthorized).not.toHaveBeenCalled();
    vi.stubGlobal('fetch',vi.fn().mockResolvedValue(new Response('{}',{status:401})));
    await expect(apiClient('',()=>token,unauthorized)('/api/swaps')).rejects.toMatchObject({status:401});expect(unauthorized).toHaveBeenCalledTimes(1);
  });
  it('uses great-circle distance and places missing coordinates last',()=>{expect(distanceKm({latitude:0,longitude:0},{latitude:0,longitude:1})).toBeCloseTo(111.195,2);expect(distanceKm({latitude:0,longitude:0},{})).toBe(Infinity);});
  it('fetches remaining station pages before sorting nearest stations',async()=>{const request=vi.fn().mockResolvedValueOnce({items:[1],totalCount:2}).mockResolvedValueOnce({items:[2],totalCount:2});expect(await allPages(request,'/api/stations')).toEqual([1,2]);expect(request.mock.calls[1][0]).toContain('page=2');});
  it('keeps idempotency header and adds the current user token',async()=>{
    const fetch=vi.fn().mockResolvedValue(new Response(JSON.stringify({data:{swapSessionId:12}}),{status:202}));vi.stubGlobal('fetch',fetch);
    const result=await apiClient('http://localhost:8080/',()=> 'token')('/api/swaps',{method:'POST',headers:{'Idempotency-Key':'same-operation'},body:'{}'});
    expect(result).toEqual({swapSessionId:12});const headers=fetch.mock.calls[0][1].headers as Headers;
    expect(headers.get('Idempotency-Key')).toBe('same-operation');expect(headers.get('Authorization')).toBe('Bearer token');
  });
  it('preserves traceId on conflict rather than reporting success',async()=>{vi.stubGlobal('fetch',vi.fn().mockResolvedValue(new Response(JSON.stringify({traceId:'abc'}),{status:409})));await expect(apiClient('',()=>null)('/api/swaps')).rejects.toMatchObject({status:409,traceId:'abc'});});
  it('does not turn an aborted request into an offline error',async()=>{vi.stubGlobal('fetch',vi.fn().mockRejectedValue(new DOMException('Aborted','AbortError')));await expect(apiClient('',()=>null)('/api/stations')).rejects.toMatchObject({name:'AbortError'});});
  it('distinguishes partial completion from an ongoing operation',()=>{expect(terminalSwap('PartiallyCompleted')).toBe(true);expect(terminalSwap('InProgress')).toBe(false);expect(terminalSwap('Pending')).toBe(false);});
});
