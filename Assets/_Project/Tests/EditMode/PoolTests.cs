using System.Collections.Generic;
using ANDES.Core;
using NUnit.Framework;

namespace ANDES.Tests
{
    /// <summary>Object Pooling de Core (ADR-027): reutiliza, no duplica, respeta el tope y destruye lo que sobra.</summary>
    public class PoolTests
    {
        sealed class Piece
        {
            public bool Active, Destroyed;
            public int Uses;
        }

        static Pool<Piece> NewPool(List<Piece> made, int max = 4) => new Pool<Piece>(
            () =>
            {
                var p = new Piece();
                made.Add(p);
                return p;
            },
            p =>
            {
                p.Active = true;
                p.Uses++;
            },
            p => p.Active = false,
            p => p.Destroyed = true,
            max);

        [Test]
        public void Devolver_YSacar_ReutilizaElMismoObjeto()
        {
            var made = new List<Piece>();
            Pool<Piece> pool = NewPool(made);
            Piece a = pool.Get();
            pool.Release(a);
            Piece b = pool.Get();
            Assert.AreSame(a, b);
            Assert.AreEqual(1, made.Count);
            Assert.AreEqual(1, pool.Created);
            Assert.AreEqual(1, pool.Reused);
            Assert.IsTrue(b.Active);
            Assert.AreEqual(2, b.Uses);
        }

        [Test]
        public void Devolver_LoDesactiva()
        {
            Pool<Piece> pool = NewPool(new List<Piece>());
            Piece a = pool.Get();
            pool.Release(a);
            Assert.IsFalse(a.Active);
            Assert.AreEqual(0, pool.CountActive);
            Assert.AreEqual(1, pool.CountInactive);
        }

        [Test]
        public void DevolverDosVeces_NoLoDaADosDuenos()
        {
            Pool<Piece> pool = NewPool(new List<Piece>());
            Piece a = pool.Get();
            pool.Release(a);
            pool.Release(a);
            Assert.AreEqual(1, pool.CountInactive);
            Piece b = pool.Get(), c = pool.Get();
            Assert.AreNotSame(b, c);
        }

        [Test]
        public void PorEncimaDelTope_DestruyeLoQueSobra()
        {
            var made = new List<Piece>();
            Pool<Piece> pool = NewPool(made, max: 2);
            var used = new List<Piece> { pool.Get(), pool.Get(), pool.Get() };
            foreach (Piece p in used) pool.Release(p);
            Assert.AreEqual(2, pool.CountInactive);
            Assert.IsTrue(used[2].Destroyed);
        }

        [Test]
        public void Precalentar_CreaPorAdelantadoYDesactivados()
        {
            var made = new List<Piece>();
            Pool<Piece> pool = NewPool(made);
            pool.Prewarm(3);
            Assert.AreEqual(3, made.Count);
            Assert.AreEqual(3, pool.CountInactive);
            foreach (Piece p in made) Assert.IsFalse(p.Active);
            pool.Get();
            Assert.AreEqual(3, pool.Created, "sacar uno precalentado no crea");
        }

        [Test]
        public void Clear_DestruyeLosGuardados()
        {
            var made = new List<Piece>();
            Pool<Piece> pool = NewPool(made);
            pool.Prewarm(2);
            pool.Clear();
            Assert.AreEqual(0, pool.CountInactive);
            foreach (Piece p in made) Assert.IsTrue(p.Destroyed);
        }

        [Test]
        public void UnaCuerdaQueVaYViene_NoCreaMasDeLaCuenta()
        {
            // 4 escaladores que se atan y se desatan 50 veces: nunca hacen falta más de 4 cuerdas.
            var made = new List<Piece>();
            Pool<Piece> pool = NewPool(made);
            for (int round = 0; round < 50; round++)
            {
                var tied = new List<Piece>();
                for (int i = 0; i < 4; i++) tied.Add(pool.Get());
                foreach (Piece p in tied) pool.Release(p);
            }
            Assert.AreEqual(4, made.Count);
        }
    }
}
