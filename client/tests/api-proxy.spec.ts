import { test, expect } from '@playwright/test';
import { createServer } from 'node:http';

test('клиент передаёт API-запрос и cookie тестовому серверу', async ({ request }) => {
  const backend = createServer((req,res) => {
    res.setHeader('content-type','application/json');
    res.end(JSON.stringify({ path:req.url, cookie:req.headers.cookie }));
  });
  await new Promise<void>((resolve,reject) => backend.once('error',reject).listen(5089,'127.0.0.1',resolve));
  try {
    const response = await request.get('/api/profile',{headers:{cookie:'demo=1'}});
    expect(response.status()).toBe(200);
    expect(await response.json()).toEqual({path:'/api/profile',cookie:'demo=1'});
  } finally { backend.close(); }
});
