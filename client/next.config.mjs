const backend = process.env.TRIPSPLIT_API_URL ?? 'http://127.0.0.1:5080';

export default {
  async rewrites() {
    return [{ source: '/api/:path*', destination: backend + '/api/:path*' }];
  },
};
